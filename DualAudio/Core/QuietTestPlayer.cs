using NAudio.Wave;

namespace DualAudio.Core;

/// <summary>A single explicit, cancellable audition; construction, routing and reconnection never play it.</summary>
public sealed class QuietTestPlayer : IDisposable
{
    private readonly Func<string, ISampleProvider, CancellationToken, Task> playOutput;
    private readonly object gate = new();
    private CancellationTokenSource? active;
    private bool disposed;

    public QuietTestPlayer() : this(PlayOnDeviceAsync) { }

    public QuietTestPlayer(Func<string, ISampleProvider, CancellationToken, Task> playOutput)
        => this.playOutput = playOutput ?? throw new ArgumentNullException(nameof(playOutput));

    public async Task PlayAsync(string? sourceId, string? targetId, double copyGain,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || string.IsNullOrWhiteSpace(targetId) ||
            StringComparer.OrdinalIgnoreCase.Equals(sourceId, targetId))
            throw new ArgumentException("Выберите доступный источник и другой дополнительный выход.");

        CancellationTokenSource session;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (active != null) throw new InvalidOperationException("Тест уже выполняется.");
            cancellationToken.ThrowIfCancellationRequested();
            active = session = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        }
        try
        {
            await playOutput(targetId, new QuietTestSignal(copyGain), session.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (gate) active = null;
            session.Dispose();
        }
    }

    public void Cancel() { lock (gate) active?.Cancel(); }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            active?.Cancel();
        }
    }

    private static async Task PlayOnDeviceAsync(string targetId, ISampleProvider signal, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var device = WasapiAudioBackend.OpenRenderDevice(targetId);

        // Explicit endpoint only. No stream migration, no mixer/session/master volume writes.
        using var player = new WasapiPlayerBuilder().WithDevice(device).WithSharedMode().WithLatency(50).Build();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception is { } error) stopped.TrySetException(error);
            else stopped.TrySetResult();
        }
        player.PlaybackStopped += OnStopped;
        try
        {
            player.Init(signal.ToWaveProvider());
            token.ThrowIfCancellationRequested();
            player.Play();
            // The samples themselves end after 250 ms, independently of notification delivery.
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
        }
        finally { player.PlaybackStopped -= OnStopped; } // Dispose also stops and joins the player.
    }
}
