namespace DualAudio.Core;

public sealed partial class AudioRouter
{
    /// <summary>Changes this copy only. Zero drops stale delayed audio and bypasses the delay.</summary>
    public void SetDelay(string targetId, int milliseconds)
    {
        lock (_lifecycle)
        {
            if (_session is not null && _session.Copies.TryGetValue(targetId, out var copy))
                copy.SetDelay(CompensationDelayProvider.NormalizeMilliseconds(milliseconds));
        }
    }
}
