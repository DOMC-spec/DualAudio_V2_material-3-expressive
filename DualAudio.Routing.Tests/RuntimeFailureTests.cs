using System.Collections.Concurrent;
using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class RuntimeFailureTests
{
    [TestMethod]
    public void ThrowingCopyDoesNotStarveOtherOutputsAndNoDeadCopyClaimsToRun()
    {
        var owner = new Pump();
        var backend = new FakeBackend();
        using var controller = Controller(backend, owner);
        controller.SetTargets([new("bad"), new("good")]);
        controller.Start();
        var bad = backend.Source.Copies["bad"];
        var good = backend.Source.Copies["good"];
        bad.OnWrite = () => throw new InvalidOperationException("lost output");
        Task.Run(() => backend.Source.Emit([1, 2])).GetAwaiter().GetResult();
        Assert.AreEqual(2, good.Bytes);
        Assert.AreEqual(0, bad.DisposeCount, "Driver callback must not perform blocking disposal.");
        owner.Drain();
        Assert.AreEqual(1, bad.DisposeCount);
        Assert.AreEqual(0, good.DisposeCount);
        Assert.IsTrue(controller.Result.IsRunning);
        var failed = controller.Result.Targets.Single(t => t.Id == "bad");
        Assert.AreEqual(TargetState.Failed, failed.State);
        Assert.AreEqual("lost output", failed.Error);

        good.OnWrite = () => throw new InvalidOperationException("last output lost");
        backend.Source.Emit([1]);
        owner.Drain();
        Assert.IsFalse(controller.Result.IsRunning);
        Assert.IsTrue(controller.RunRequested);
        Assert.AreEqual(1, backend.Source.DisposeCount);
        Assert.AreEqual(1, good.DisposeCount);
    }

    [TestMethod]
    public void CaptureFaultIsStickyAcrossRefreshAndRetryUsesSavedSettings()
    {
        var owner = new Pump();
        var backend = new FakeBackend();
        using var controller = Controller(backend, owner);
        controller.SetTargets([new("good", .25, 30)]);
        controller.Start();
        var old = backend.Source.CurrentStopped!;
        Task.Run(() => old(new InvalidOperationException("capture stopped"))).GetAwaiter().GetResult();
        Assert.AreEqual(0, backend.Source.DisposeCount);
        owner.Drain();
        Assert.IsFalse(controller.Result.IsRunning);
        Assert.AreEqual("capture stopped", controller.Result.Error);
        Assert.AreEqual(TargetState.Failed, controller.Result.Targets.Single().State);
        controller.Sources.Refresh();
        controller.Sources.Refresh();
        Assert.AreEqual(1, backend.OpenCount);
        controller.Retry("good");
        Assert.IsTrue(controller.Result.IsRunning);
        Assert.AreEqual(.25f, backend.Source.Copies["good"].GainAtPlay);
        Assert.AreEqual(30, backend.Source.Copies["good"].DelayAtPlay);
        old(null);
        owner.Drain();
        Assert.IsTrue(controller.Result.IsRunning);
    }

    [TestMethod]
    public void UnexpectedPlaybackEndFailsOnlyThatCopy_AndQueuedOldStopCannotKillReplacement()
    {
        var owner = new Pump();
        var backend = new FakeBackend();
        using var controller = Controller(backend, owner);
        controller.SetTargets([new("bad"), new("good")]);
        controller.Start();
        backend.Source.Copies["bad"].CurrentStopped!(null);
        owner.Drain();
        var bad = controller.Result.Targets.Single(t => t.Id == "bad");
        Assert.AreEqual(TargetState.Failed, bad.State);
        Assert.IsFalse(string.IsNullOrEmpty(bad.Error));
        Assert.IsTrue(controller.Result.IsRunning);
        controller.Retry("bad");
        backend.Source.Copies["bad"].CurrentStopped!(new Exception("queued from old output"));
        controller.SetTargets([new("good")]);
        controller.SetTargets([new("bad"), new("good")]);
        owner.Drain();
        Assert.AreEqual(TargetState.Running, controller.Result.Targets.Single(t => t.Id == "bad").State);
        Assert.AreEqual(0, backend.Source.Copies["bad"].DisposeCount);
        Assert.AreEqual(0, backend.Source.Copies["good"].DisposeCount);
    }

    private static SourceRouteController Controller(FakeBackend backend, Pump owner)
    {
        var before = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(owner);
            return new(new Catalog(), new(backend));
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }

    private sealed class Pump : SynchronizationContext
    {
        private readonly ConcurrentQueue<Action> queue = new();
        public override void Post(SendOrPostCallback callback, object? state) => queue.Enqueue(() => callback(state));
        public void Drain() { while (queue.TryDequeue(out var callback)) callback(); }
    }

    private sealed class Catalog : IEndpointCatalog
    {
        public EndpointSnapshot Read() => new("source", [new("source", "Source"), new("bad", "Bad"), new("good", "Good")]);
        public event EventHandler? Changed { add { } remove { } }
        public void Dispose() { }
    }
}
