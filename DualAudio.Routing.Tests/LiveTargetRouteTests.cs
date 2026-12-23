using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class LiveTargetRouteTests
{
    [TestMethod]
    public void ChangedSourceMustBeSuspendedBeforeAttachingCopies()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var route = new LiveTargetRoute(router);
        string[] present = ["S", "A", "B"];
        route.Update("S", [new("B")], present);
        Assert.ThrowsExactly<InvalidOperationException>(() => route.Update("A", [new("S")], present));
        Assert.IsFalse(backend.Source.Copies.ContainsKey("S"));
        Assert.AreEqual(0, backend.Source.Copies["B"].DisposeCount);
    }

    [TestMethod]
    public void FailedCopyKeepsItsOwnErrorAcrossUnrelatedNotifications_HealthyCopyContinues()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var route = new LiveTargetRoute(router);
        backend.Source.FailingId = "bad";
        RouteTarget[] selected = [new("keep"), new("bad")];
        route.Update("S", selected, ["S", "keep", "bad"]);
        var original = backend.Source.Copies["keep"];
        var failed = route.Update("S", selected, ["S", "keep", "bad", "other"]);
        var bad = failed.Targets.Single(t => t.Id == "bad");
        Assert.AreEqual(TargetState.Failed, bad.State);
        Assert.AreEqual("target unavailable", bad.Error);
        Assert.IsTrue(failed.IsRunning);
        backend.Source.FailingId = null;
        var retry = route.Update("S", selected, ["S", "keep", "bad"], retryId: "bad");
        Assert.AreEqual(TargetState.Running, retry.Targets.Single(t => t.Id == "bad").State);
        Assert.AreSame(original, backend.Source.Copies["keep"]);
    }

    [TestMethod]
    public void LiveSettingsApplyWithoutReplacingTheStream()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var route = new LiveTargetRoute(router);
        route.Update("S", [new("A", .5, 15)], ["S", "A"]);
        var original = backend.Source.Copies["A"];
        route.Update("S", [new("A", .3, 60)], ["S", "A"]);
        Assert.AreSame(original, backend.Source.Copies["A"]);
        Assert.AreEqual(.3f, original.Gain);
        Assert.AreEqual(60, original.Delay);
        Assert.AreEqual(1, backend.OpenCount);
    }

    [TestMethod]
    public void SourceSuspensionRestoresPreviousCopiesButRemembersTargetLossDuringSuspension()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var route = new LiveTargetRoute(router);
        RouteTarget[] selected = [new("keep"), new("phones")];
        route.Update("S", selected, ["S", "keep", "phones"], false);
        route.Suspend();
        route.ObserveWhileSuspended(selected, ["keep"]);
        route.ObserveWhileSuspended(selected, ["keep", "phones"]);
        Assert.AreEqual(1, backend.OpenCount);
        var result = route.Update("new-S", selected, ["new-S", "keep", "phones"], false);
        Assert.IsTrue(result.IsRunning);
        Assert.AreEqual(TargetState.Running, result.Targets.Single(t => t.Id == "keep").State);
        Assert.AreEqual(TargetState.AwaitingRetry, result.Targets.Single(t => t.Id == "phones").State);
        Assert.AreEqual(2, backend.OpenCount);
    }

    [TestMethod]
    public void ReplacingOneLiveCopyKeepsTheOriginalCaptureAndRemainingCopy()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var route = new LiveTargetRoute(router);
        string[] present = ["S", "A", "B", "C"];
        var started = route.Update("S", [new("A"), new("B")], present);
        Assert.IsTrue(started.IsRunning);
        var oldA = backend.Source.Copies["A"];
        var oldB = backend.Source.Copies["B"];
        backend.Source.Emit([1]);
        var changed = route.Update("S", [new("A"), new("C", .25)], present);
        Assert.IsTrue(changed.IsRunning);
        Assert.AreEqual(1, backend.OpenCount);
        Assert.AreSame(oldA, backend.Source.Copies["A"]);
        Assert.AreEqual(0, oldA.DisposeCount);
        Assert.AreEqual(1, oldB.DisposeCount);
        Assert.AreEqual(.25f, backend.Source.Copies["C"].GainAtPlay);
        backend.Source.Emit([2, 3]);
        Assert.AreEqual(3, oldA.Bytes);
        Assert.AreEqual(1, oldB.Bytes);
        Assert.AreEqual(2, backend.Source.Copies["C"].Bytes);
    }

    [TestMethod]
    public void MissingLastCopyStopsCapture_ExplicitRetryAppliesItsSavedSettingsBeforePlayback()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var route = new LiveTargetRoute(router);
        RouteTarget[] selected = [new("phones", .2, 45)];
        route.Update("S", selected, ["S", "phones"], false);
        var missing = route.Update("S", selected, ["S", "other"], false);
        Assert.IsFalse(missing.IsRunning);
        Assert.AreEqual(1, backend.Source.DisposeCount);
        Assert.AreEqual(TargetState.Missing, missing.Targets.Single().State);
        var held = route.Update("S", selected, ["S", "other", "phones"], false);
        Assert.AreEqual(TargetState.AwaitingRetry, held.Targets.Single().State);
        Assert.AreEqual(1, backend.OpenCount);
        var restored = route.Update("S", selected, ["S", "other", "phones"], false, "phones");
        Assert.IsTrue(restored.IsRunning);
        Assert.AreEqual(.2f, backend.Source.Copies["phones"].GainAtPlay);
        Assert.AreEqual(45, backend.Source.Copies["phones"].DelayAtPlay);
        Assert.IsFalse(backend.Source.Copies.ContainsKey("other"));
    }
}
