using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class SafeRoutingTests
{
    [TestMethod]
    public async Task StopDrainsAnInFlightPacketAndDoesNotHoldItsCallbackLockWhileClosingCapture()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        router.StartRouting("S", [new("A")]);
        var oldCallback = backend.Source.CurrentCallback!;
        var copy = backend.Source.Copies["A"];
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        copy.OnWrite = () => { entered.Set(); Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(4))); };
        var packet = Task.Run(() => backend.Source.Emit([1, 2]));
        Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(4)));
        // Simulate a driver joining a queued packet from within its Dispose method.
        using var stopping = new ManualResetEventSlim();
        backend.Source.OnDispose = () =>
            Task.Run(() => oldCallback([3])).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        var stop = Task.Run(() => { stopping.Set(); router.StopRouting(); });
        Assert.IsTrue(stopping.Wait(TimeSpan.FromSeconds(4)));
        release.Set();
        await Task.WhenAll(packet, stop).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.AreEqual(2, copy.Bytes);
        Assert.IsTrue(backend.Source.CompletedDispose);
    }

    [TestMethod]
    public void UnavailableSourceDoesNotLeavePlayingCopies()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        Assert.IsFalse(router.StartRouting(null, [new("A")]).IsRunning);
        Assert.AreEqual(0, backend.OpenCount);
        backend.Source.FailOnStart = true;
        var result = router.StartRouting("S", [new("A")]);
        Assert.IsFalse(result.IsRunning);
        StringAssert.Contains(result.Error, "source unavailable");
        Assert.AreEqual(TargetState.Failed, result.Targets.Single().State);
        Assert.AreEqual(1, backend.Source.DisposeCount);
        Assert.AreEqual(1, backend.Source.Copies["A"].DisposeCount);
        Assert.IsNull(backend.Source.CurrentCallback);
    }

    [TestMethod]
    public void SliderChangesOnlyItsActiveCopy_AndCannotAmplifyAboveUnity()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        router.SetGain("S", 1);
        Assert.AreEqual(0, backend.OpenCount);
        router.StartRouting("S", [new("A", .35), new("B", .8)]);
        var a = backend.Source.Copies["A"];
        var b = backend.Source.Copies["B"];
        router.SetGain("s", 1);
        router.SetGain("A", double.NaN);
        Assert.AreEqual(0f, a.Gain);
        router.SetGain("a", 9);
        Assert.AreEqual(1f, a.Gain);
        router.SetGain("A", -1);
        Assert.AreEqual(0f, a.Gain);
        Assert.AreEqual(.8f, b.Gain);
        Assert.HasCount(2, backend.Source.Copies);
    }

    [TestMethod]
    public void StopAndDisposeReleaseOnce_AndOldPacketsCannotReachRestartedRoute()
    {
        var backend = new FakeBackend();
        var router = new AudioRouter(backend);
        router.StartRouting("S", [new("A")]);
        var oldCallback = backend.Source.CurrentCallback!;
        var firstCopy = backend.Source.Copies["A"];
        Parallel.Invoke(router.StopRouting, router.StopRouting);
        Assert.AreEqual(1, backend.Source.DisposeCount);
        Assert.AreEqual(1, firstCopy.DisposeCount);
        router.StartRouting("S", [new("B")]);
        oldCallback([9]);
        Assert.AreEqual(0, backend.Source.Copies["B"].Bytes);
        backend.Source.Emit([1]);
        Assert.AreEqual(1, backend.Source.Copies["B"].Bytes);
        Parallel.Invoke(router.StopRouting, router.Dispose, router.Dispose);
        Assert.AreEqual(2, backend.Source.DisposeCount);
        Assert.AreEqual(1, backend.Source.Copies["B"].DisposeCount);
        Assert.IsNull(backend.Source.CurrentCallback);
        Assert.ThrowsExactly<ObjectDisposedException>(() => router.StartRouting("S", [new("A")]));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FailedOutputIsReportedAndReleased_OnlyRemainingGoodOutputsRun(bool includeGood)
    {
        var backend = new FakeBackend();
        backend.Source.FailingId = "bad";
        using var router = new AudioRouter(backend);
        var result = router.StartRouting("S", includeGood ? [new("bad"), new("good")] : [new("bad")]);
        Assert.AreEqual(includeGood, result.IsRunning);
        Assert.AreEqual(includeGood, backend.Source.Started);
        Assert.AreEqual(TargetState.Failed, result.Targets[0].State);
        Assert.AreEqual("target unavailable", result.Targets[0].Error);
        Assert.AreEqual(1, backend.Source.Copies["bad"].DisposeCount);
        if (!includeGood) Assert.IsFalse(string.IsNullOrEmpty(result.Error));
        backend.Source.Emit([1]);
        Assert.AreEqual(0, backend.Source.Copies["bad"].Bytes);
        if (includeGood) Assert.AreEqual(1, backend.Source.Copies["good"].Bytes);
    }

    [TestMethod]
    public void StartsOnlyUniqueAdditionalCopies_AtRequestedGainBeforePlayback()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var result = router.StartRouting("S", [new("s"), new("A", .25), new("a", .9), new("B", 2)]);
        Assert.IsTrue(result.IsRunning);
        CollectionAssert.AreEqual(new[] { TargetState.ExcludedSource, TargetState.Running, TargetState.Duplicate, TargetState.Running },
            result.Targets.Select(t => t.State).ToArray());
        CollectionAssert.AreEqual(new[] { "A", "B" }, backend.Source.Copies.Keys.ToArray());
        Assert.AreEqual(.25f, backend.Source.Copies["A"].GainAtPlay);
        Assert.AreEqual(1f, backend.Source.Copies["B"].GainAtPlay);
        backend.Source.Emit([1, 2, 3]);
        Assert.AreEqual(3, backend.Source.Copies["A"].Bytes);
        Assert.AreEqual(3, backend.Source.Copies["B"].Bytes);
    }

    [TestMethod]
    public void NoAdditionalTarget_NeverOpensSourceOrClaimsToRun()
    {
        var backend = new FakeBackend();
        using var router = new AudioRouter(backend);
        var result = router.StartRouting("source", [new RouteTarget("source")]);
        Assert.IsFalse(result.IsRunning);
        Assert.IsFalse(string.IsNullOrEmpty(result.Error));
        Assert.AreEqual(0, backend.OpenCount);
    }
}
internal sealed class FakeBackend : IAudioBackend
{
    public int OpenCount { get; private set; }
    public FakeSource Source { get; } = new();
    public IAudioSource OpenSource(string id) { OpenCount++; return Source; }
}
