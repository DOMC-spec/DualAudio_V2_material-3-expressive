using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class CopyDelayTests
{
    [TestMethod]
    public void StartEditAndResetAffectOnlySelectedCopyWithoutChangingGain()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        router.SetDelay("A", 500);
        Assert.AreEqual(0, backend.OpenCount);
        var result = router.StartRouting("S", [new("A", .35, 18), new("B", .8, 999)]);
        Assert.IsTrue(result.IsRunning);
        var a = backend.Source.Copies["A"];
        var b = backend.Source.Copies["B"];
        Assert.AreEqual(20, a.DelayAtPlay);
        Assert.AreEqual(500, b.DelayAtPlay);
        router.SetDelay("a", 147);
        Assert.AreEqual(145, a.Delay);
        router.SetDelay("A", -1);
        Assert.AreEqual(0, a.Delay);
        Assert.AreEqual(500, b.Delay);
        Assert.AreEqual(.35f, a.Gain);
        Assert.AreEqual(.8f, b.Gain);
        Assert.HasCount(2, backend.Source.Copies);
    }
}
