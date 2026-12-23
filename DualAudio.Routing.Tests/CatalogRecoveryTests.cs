using System.Runtime.InteropServices;
using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class CatalogRecoveryTests
{
    [TestMethod]
    public void TransientReadErrorKeepsLiveInventoryButSuccessfulEmptyEnumerationDropsIt()
    {
        var owner = new Pump();
        var feed = new Feed();
        var backend = new FakeBackend();
        using var route = new SourceRouteController(new WindowsEndpointCatalog(owner, feed), new AudioRouter(backend, owner));
        route.SetTargets([new("phones")]);
        route.Start();
        var phones = backend.Source.Copies["phones"];
        feed.Fail = true;
        feed.Change();
        owner.Drain();
        Assert.IsTrue(route.Result.IsRunning);
        Assert.IsNotNull(route.Sources.Snapshot.Error);
        Assert.AreEqual(0, phones.DisposeCount);
        feed.Fail = false;
        feed.Snapshot = new(null, []);
        feed.Change();
        owner.Drain();
        Assert.IsTrue(route.WaitingForSource);
        Assert.IsFalse(route.Result.IsRunning);
        Assert.AreEqual(1, phones.DisposeCount);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RapidUnplugReplugClosesOldOutputAndHonorsReconnectWithoutTouchingHealthyCopy(bool auto)
    {
        var owner = new Pump();
        var feed = new Feed();
        var backend = new FakeBackend();
        using var route = new SourceRouteController(new WindowsEndpointCatalog(owner, feed), new AudioRouter(backend, owner));
        route.SetTargets([new("phones", .22, 35), new("keep")], auto);
        route.Start();
        var old = backend.Source.Copies["phones"];
        var keep = backend.Source.Copies["keep"];
        feed.Change("PHONES"); // State changed to inactive.
        feed.Change();         // Same ID is active again before the dispatched inventory read.
        owner.Drain();
        Assert.AreEqual(1, old.DisposeCount);
        Assert.AreEqual(0, keep.DisposeCount);
        var state = route.Result.Targets.Single(t => t.Id == "phones").State;
        Assert.AreEqual(auto ? TargetState.Running : TargetState.AwaitingRetry, state);
        if (!auto) route.Retry("phones");
        Assert.AreEqual(1, backend.OpenCount);
        var current = backend.Source.Copies["phones"];
        Assert.AreNotSame(old, current);
        Assert.AreEqual(.22f, current.GainAtPlay);
        Assert.AreEqual(35, current.DelayAtPlay);
    }

    [TestMethod]
    public void CoalescedLossOfSourceAndOutputDoesNotBypassOptOut()
    {
        var owner = new Pump();
        var feed = new Feed();
        var backend = new FakeBackend();
        using var route = new SourceRouteController(new WindowsEndpointCatalog(owner, feed), new AudioRouter(backend, owner));
        route.SetTargets([new("phones"), new("keep")], false);
        route.Start();
        var previous = backend.Source.Copies["keep"];
        feed.Change("source");
        feed.Change("phones");
        feed.Change();
        owner.Drain();
        Assert.AreEqual(2, backend.OpenCount);
        Assert.AreEqual(1, previous.DisposeCount);
        Assert.AreEqual(TargetState.Running, route.Result.Targets.Single(t => t.Id == "keep").State);
        Assert.AreEqual(TargetState.AwaitingRetry, route.Result.Targets.Single(t => t.Id == "phones").State);
    }

    private sealed class Pump : SynchronizationContext
    {
        private readonly Queue<Action> queue = new();
        public override void Post(SendOrPostCallback d, object? state) => queue.Enqueue(() => d(state));
        public void Drain() { while (queue.TryDequeue(out var callback)) callback(); }
    }
    private sealed class Feed : IRenderEndpointFeed
    {
        public EndpointSnapshot Snapshot = new("source", [new("source", "S"), new("phones", "Phones"), new("keep", "Keep")]);
        public bool Fail;
        public EndpointSnapshot Read() => Fail ? throw new COMException("Inventory read interrupted") : Snapshot;
        public event Action<string?>? InventoryChanged;
        public void Change(string? lost = null) => InventoryChanged?.Invoke(lost);
        public void Dispose() { }
    }
}
