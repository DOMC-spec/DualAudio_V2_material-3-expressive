using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace DualAudio.Routing.Tests;

internal sealed class FakeSource : IAudioSource, IAudioStreamLifetime
{
    public event Action<Exception?>? Stopped;
    public Action<Exception?>? CurrentStopped => Stopped;
    public Dictionary<string, FakeCopy> Copies { get; } = [];
    public event AudioPacketHandler? DataAvailable;
    public AudioPacketHandler? CurrentCallback => DataAvailable;
    public int DisposeCount { get; private set; }
    public void Emit(byte[] data) => DataAvailable?.Invoke(data);
    public string? FailingId { get; set; }
    public bool Started { get; private set; }
    public IAudioCopy OpenCopy(string id) => Copies[id] = new FakeCopy { FailOnPlay = FailingId == id };
    public bool FailOnStart { get; set; }
    public void Start()
    {
        if (FailOnStart) throw new InvalidOperationException("source unavailable");
        Started = true;
    }
    public Action? OnDispose { get; set; }
    public bool CompletedDispose { get; private set; }
    public void Dispose()
    {
        DisposeCount++;
        OnDispose?.Invoke();
        CompletedDispose = true;
    }
}
internal sealed class FakeCopy : IAudioCopy, IAudioStreamLifetime
{
    public event Action<Exception?>? Stopped;
    public Action<Exception?>? CurrentStopped => Stopped;
    public float? Gain { get; private set; }
    public float? GainAtPlay { get; private set; }
    public int? DelayAtPlay { get; private set; }
    public int? Delay { get; private set; }
    public void SetDelay(int milliseconds) => Delay = milliseconds;
    public int Bytes { get; private set; }
    public Action? OnWrite { get; set; }
    public void SetGain(float gain) => Gain = gain;
    public bool FailOnPlay { get; init; }
    public int DisposeCount { get; private set; }
    public void Play()
    {
        if (FailOnPlay) throw new InvalidOperationException("target unavailable");
        GainAtPlay = Gain;
        DelayAtPlay = Delay;
    }
    public void Write(ReadOnlySpan<byte> data)
    {
        OnWrite?.Invoke();
        ObjectDisposedException.ThrowIf(DisposeCount > 0, this);
        Bytes += data.Length;
    }
    public void Dispose() => DisposeCount++;
}
