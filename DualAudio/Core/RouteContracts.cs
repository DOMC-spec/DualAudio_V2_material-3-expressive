namespace DualAudio.Core;

public sealed record RouteTarget(string Id, double Gain = 1, int DelayMilliseconds = 0);
public enum TargetState { Running, ExcludedSource, Duplicate, Invalid, Failed, Missing, AwaitingRetry }
public sealed record TargetResult(string Id, TargetState State, string? Error = null);
public sealed record RouteResult(bool IsRunning, IReadOnlyList<TargetResult> Targets, string? Error = null);

/// <summary>Opens the selected render endpoint for loopback; never controls Windows volume.</summary>
public interface IAudioBackend
{
    IAudioSource OpenSource(string id);
}

/// <summary>Driver stop notification: null means an unexpected end without a native exception.</summary>
public interface IAudioStreamLifetime
{
    event Action<Exception?>? Stopped;
}

public delegate void AudioPacketHandler(ReadOnlySpan<byte> data);

public interface IAudioSource : IDisposable
{
    // Buffer is borrowed and valid only for the duration of this callback.
    event AudioPacketHandler? DataAvailable;
    IAudioCopy OpenCopy(string targetId);
    void Start();
}
public interface IAudioCopy : IDisposable
{
    void SetGain(float gain);
    void SetDelay(int milliseconds);
    void Play();
    // Copies the borrowed packet into this output's bounded buffer.
    void Write(ReadOnlySpan<byte> data);
}
