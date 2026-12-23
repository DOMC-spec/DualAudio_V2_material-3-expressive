using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Signal.Tests;

[TestClass]
public sealed class QuietSignalTests
{
    [TestMethod]
    public void SignalHasSoftEdgesAndNeverExceedsCapEvenAtExcessGain()
    {
        var signal = new QuietTestSignal(40);
        var block = new float[173]; // reads need not align to frames
        var samples = new List<float>();
        int n;
        while ((n = signal.Read(block)) != 0 && samples.Count < 32000)
            samples.AddRange(block.Take(n));
        Assert.HasCount(48000 * 2 / 4, samples); // 250 ms, stereo
        float peak = samples.Max(v => Math.Abs(v));
        Assert.IsTrue(peak > 0.02f && peak <= 0.025f);
        Assert.AreEqual(0f, samples[0]);
        Assert.AreEqual(0f, samples[^1]);
        for (int i = 0; i < samples.Count; i += 2)
            Assert.AreEqual(samples[i], samples[i+1]);
    }
}
