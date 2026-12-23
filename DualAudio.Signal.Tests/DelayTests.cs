using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;

namespace DualAudio.Signal.Tests;

[TestClass]
public sealed class DelayTests
{
    // At 1 kHz each stereo frame accounts for exactly 1 ms.
    [TestMethod]
    public void FiveMillisecondsDelaysStereoFramesAcrossReads()
    {
        var input = new ArraySource(1,-1, 2,-2, 3,-3, 4,-4, 5,-5, 6,-6);
        var delayed = new CompensationDelayProvider(input) { DelayMilliseconds = 5 };
        float[] first = new float[8], second = new float[4];
        Assert.AreEqual(8, delayed.Read(first));
        Assert.AreEqual(4, delayed.Read(second));
        CollectionAssert.AreEqual(new float[8], first);
        CollectionAssert.AreEqual(new float[] { 0,0,1,-1 }, second);
    }

    [TestMethod]
    public void ShortClipHasCompleteTailEvenWhenInputEndsBeforeDelay()
    {
        var delayed = new CompensationDelayProvider(new ArraySource(1,-1, 2,-2)) { DelayMilliseconds = 5 };
        var heard = new List<float>();
        var block = new float[4];
        for (int i = 0; i < 10; i++)
        {
            int read = delayed.Read(block);
            if (read == 0) break;
            heard.AddRange(block.Take(read));
        }
        CollectionAssert.AreEqual(new float[] { 0,0,0,0,0,0,0,0,0,0,1,-1,2,-2 }, heard);
        Assert.AreEqual(0, delayed.Read(block));
    }

    [TestMethod]
    public void LiveEditsDoNotReplayPreviouslyHeardAudioAndResetReturnsToLiveInput()
    {
        float[] frames = Enumerable.Range(1, 25).SelectMany(i => new float[] { i, -i }).ToArray();
        var delayed = new CompensationDelayProvider(new ArraySource(frames));
        var block = new float[10];
        delayed.Read(block);
        CollectionAssert.AreEqual(frames[..10], block); // bypass (frames 1-5)
        delayed.DelayMilliseconds = 5;
        delayed.Read(block);
        CollectionAssert.AreEqual(new float[10], block);
        delayed.DelayMilliseconds = 10;
        delayed.Read(block);
        CollectionAssert.AreEqual(new float[10], block);
        delayed.DelayMilliseconds = 6; // snap to 5; discard the oldest 5 frames
        delayed.Read(block);
        CollectionAssert.AreEqual(frames[20..30], block);
        delayed.DelayMilliseconds = 0;
        delayed.Read(block);
        CollectionAssert.AreEqual(frames[40..50], block);
        Assert.AreEqual(0, delayed.Read(block)); // no stale tail after bypass
    }

    [TestMethod]
    public void MaximumDelayStaysBoundedAndSurvivesRingWrap()
    {
        float[] frames = Enumerable.Range(1, 3000).SelectMany(i => new float[] { i, -i }).ToArray();
        var delayed = new CompensationDelayProvider(new ArraySource(frames)) { DelayMilliseconds = int.MaxValue };
        Assert.AreEqual(500, delayed.DelayMilliseconds);
        float[] output = new float[frames.Length];
        for (int i = 0; i < output.Length; i += 6) Assert.AreEqual(6, delayed.Read(output.AsSpan(i,6)));
        CollectionAssert.AreEqual(new float[1000], output[..1000]);
        CollectionAssert.AreEqual(frames[..^1000], output[1000..]);
        delayed.DelayMilliseconds = int.MinValue;
        Assert.AreEqual(0, delayed.DelayMilliseconds);
    }

    private sealed class ArraySource(params float[] samples) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(1000, 2);
        private int cursor;
        public int Read(Span<float> buffer)
        {
            int n = Math.Min(samples.Length - cursor, buffer.Length);
            samples.AsSpan(cursor, n).CopyTo(buffer);
            cursor += n;
            return n;
        }
    }
}
