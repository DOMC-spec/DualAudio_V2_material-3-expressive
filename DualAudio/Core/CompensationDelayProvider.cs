using NAudio.Wave;

namespace DualAudio.Core;

/// <summary>One fixed-capacity delay line per copy. The render thread owns its sample history.</summary>
public sealed class CompensationDelayProvider : ISampleProvider
{
    private readonly ISampleProvider source;
    private readonly float[] history;
    private int first, next, queued, silence, applied;
    private int milliseconds;

    public CompensationDelayProvider(ISampleProvider source)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        history = new float[SampleCount(500)];
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    public int DelayMilliseconds
    {
        get => Volatile.Read(ref milliseconds);
        set => Volatile.Write(ref milliseconds, NormalizeMilliseconds(value));
    }

    public static int NormalizeMilliseconds(int value) => (Math.Clamp(value, 0, 500) + 2) / 5 * 5;

    private int SampleCount(int ms) =>
        checked((int)(((long)WaveFormat.SampleRate * ms + 500) / 1000) * WaveFormat.Channels);

    public int Read(Span<float> buffer)
    {
        int delay = SampleCount(DelayMilliseconds);
        if (delay == 0)
        {
            queued = first = next = silence = applied = 0;
            return source.Read(buffer);
        }

        // Shrinking skips the oldest queued frames; expanding inserts only missing silence.
        if (delay != applied)
        {
            int change = delay - applied;
            silence += change;
            if (silence < 0)
            {
                int skip = Math.Min(queued, -silence);
                first = (first + skip) % history.Length;
                queued -= skip;
                silence = 0;
            }
            applied = delay;
        }
        int count = source.Read(buffer);
        if (count == 0)
        {
            if (queued == 0) return 0;
            int n = Math.Min(buffer.Length, silence + queued);
            for (int i = 0; i < n; i++) buffer[i] = ReadDelayed();
            return n;
        }
        foreach (ref float sample in buffer[..count])
        {
            float input = sample;
            sample = ReadDelayed();
            history[next] = input;
            if (++next == history.Length) next = 0;
            queued++;
        }
        return count;
    }

    private float ReadDelayed()
    {
        if (silence > 0) { silence--; return 0; }
        float sample = history[first];
        if (++first == history.Length) first = 0;
        queued--;
        return sample;
    }
}
