using NAudio.Wave;

namespace DualAudio.Core;

/// <summary>A finite, software-attenuated 250 ms preview; generating samples never opens a device.</summary>
public sealed class QuietTestSignal(double copyGain) : ISampleProvider
{
    private const int Rate = 48000, Channels = 2, Frames = Rate / 4, FadeFrames = Rate / 100;
    private readonly double amplitude = 0.025 * (double.IsFinite(copyGain) ? Math.Clamp(copyGain, 0, 1) : 0);
    private int position;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, Channels);

    public int Read(Span<float> buffer)
    {
        int n = Math.Min(buffer.Length, Frames * Channels - position);
        for (int i = 0; i < n; i++, position++)
        {
            int frame = position / Channels;
            double envelope = Math.Min(1d, (double)Math.Min(frame, Frames - 1 - frame) / FadeFrames);
            buffer[i] = (float)(amplitude * envelope * Math.Sin(2 * Math.PI * 440 * frame / Rate));
        }
        return n;
    }
}
