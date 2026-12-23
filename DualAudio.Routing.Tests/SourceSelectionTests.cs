using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class SourceSelectionTests
{
    [TestMethod]
    public void DefaultIsTheCurrentWindowsRenderEndpointAndIsNotACopyCandidate()
    {
        var devices = new EndpointSnapshot("dock", [new("speakers", "Speakers"), new("dock", "Dock")]);

        Assert.AreEqual("dock", devices.ResolveSource(null)?.Id);
        CollectionAssert.AreEqual(new[] { "speakers" }, devices.CopyCandidates(null).Select(e => e.Id).ToArray());
    }

    [TestMethod]
    public void PinResolvesOnlyItsSavedIdEvenIfAnotherOutputBecomesDefault()
    {
        var devices = new EndpointSnapshot("dock", [new("speakers", "Audio"), new("dock", "Audio")]);
        Assert.AreEqual("speakers", devices.ResolveSource("SPEAKERS")?.Id);
        CollectionAssert.AreEqual(new[] { "dock" }, devices.CopyCandidates("speakers").Select(e => e.Id).ToArray());
        Assert.IsNull(devices.ResolveSource("unplugged"));
        Assert.IsFalse(devices.CopyCandidates("unplugged").Any());
        Assert.IsNull(new EndpointSnapshot(null, devices.Active).ResolveSource(null));
    }

    [TestMethod]
    public void NotificationsIdentifyOnlyActualSourceChangesAndRetainTheMissingPin()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("b", "B")]));
        using var selection = new SourceSelection(devices);
        var sourceChanges = new List<string?>();
        var refreshes = 0;
        selection.Changed += (_, e) =>
        {
            refreshes++;
            if (e.SourceChanged) sourceChanges.Add(selection.Source?.Id);
        };

        devices.Set(new("b", devices.Read().Active)); // follow Windows
        selection.Select("b");                         // pin same source without a restart
        devices.Set(new("a", devices.Read().Active)); // default moved; pin stays
        devices.Set(new("a", [new("a", "A")]));       // pin missing: route must wait
        Assert.AreEqual("b", selection.PinnedId);
        Assert.IsNull(selection.Source);
        devices.Set(new("a", [new("a", "A"), new("b", "B")]));

        CollectionAssert.AreEqual(new string?[] { "b", null, "b" }, sourceChanges);
        Assert.AreEqual(5, refreshes); // even target-only changes reach the UI
        selection.Dispose();
        devices.Set(new("a", [new("a", "A")]));
        Assert.AreEqual(5, refreshes);
    }

    [TestMethod]
    public void RunningRouteFollowsWindowsAndNeverCopiesBackToItsNewSource()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        var backend = new RecordingBackend();
        using var controller = new SourceRouteController(devices, new AudioRouter(backend));
        controller.SetTargets([new("b", 0.3), new("c", 0.4)]);
        controller.Start();
        var first = backend.Opened.Single();
        Assert.AreEqual("a", first.Id);
        Assert.IsTrue(controller.Result.IsRunning);

        devices.Set(new("b", devices.Read().Active));
        Assert.AreEqual(1, first.Source.DisposeCount);
        var second = backend.Opened.Last();
        Assert.AreEqual("b", second.Id);
        CollectionAssert.AreEqual(new[] { "c" }, second.Source.Copies.Keys.ToArray());
        Assert.AreEqual(0.4f, second.Source.Copies["c"].GainAtPlay);

        controller.Sources.Select("b");
        devices.Set(new("c", devices.Read().Active));
        Assert.HasCount(2, backend.Opened);
        Assert.AreEqual(0, second.Source.DisposeCount);
    }

    [TestMethod]
    public void MissingPinWaitsForTheSameEndpointAndManualStopCancelsRecovery()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("c", "C")]));
        var backend = new RecordingBackend();
        using var controller = new SourceRouteController(devices, new AudioRouter(backend));
        controller.Sources.Select("b");
        controller.SetTargets([new("c", 0.2)]);
        controller.Start();
        Assert.IsTrue(controller.WaitingForSource);
        Assert.IsFalse(controller.Result.IsRunning);
        StringAssert.Contains(controller.Result.Error, "Закреплённый");
        Assert.IsEmpty(backend.Opened);

        devices.Set(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        Assert.AreEqual("b", backend.Opened.Single().Id);
        Assert.IsTrue(controller.Result.IsRunning);
        devices.Set(new("a", [new("a", "A"), new("c", "C")]));
        Assert.AreEqual(1, backend.Opened.Single().Source.DisposeCount);
        Assert.IsTrue(controller.WaitingForSource);
        controller.Stop();
        devices.Set(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        Assert.IsFalse(controller.RunRequested);
        Assert.IsFalse(controller.WaitingForSource);
        Assert.IsFalse(controller.Result.IsRunning);
        Assert.HasCount(1, backend.Opened);
    }

    [TestMethod]
    public void TargetOnlyChangesPreserveAPlayingSourceAndUnaffectedCopy()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        var backend = new RecordingBackend();
        using var controller = new SourceRouteController(devices, new AudioRouter(backend));
        controller.SetTargets([new("b", 0.3)]);
        controller.Start();
        var source = backend.Opened.Single().Source;
        var keep = source.Copies["b"];
        controller.SetTargets([new("b", 0.3), new("c", 0.4)]);
        Assert.IsTrue(controller.Result.IsRunning);
        Assert.IsTrue(source.Copies.ContainsKey("c"));
        devices.Set(new("a", [new("a", "A"), new("b", "B")]));
        Assert.AreEqual(1, source.Copies["c"].DisposeCount);
        Assert.AreEqual(0, keep.DisposeCount);
        Assert.AreSame(keep, source.Copies["b"]);
        Assert.HasCount(1, backend.Opened);
    }

    [TestMethod]
    public void ReturnedTargetMustStillBeRetriedWhenBothItAndThePinDisconnected()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        var backend = new RecordingBackend();
        using var controller = new SourceRouteController(devices, new AudioRouter(backend));
        controller.Sources.Select("b");
        controller.SetTargets([new("c", 0.25, 30)], autoReconnect: false);
        controller.Start();
        devices.Set(new("a", [new("a", "A")]));
        devices.Set(new("a", [new("a", "A"), new("c", "C")]));
        devices.Set(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        Assert.IsTrue(controller.RunRequested);
        Assert.IsFalse(controller.WaitingForSource);
        Assert.IsFalse(controller.Result.IsRunning);
        Assert.AreEqual(TargetState.AwaitingRetry, controller.Result.Targets.Single().State);
        Assert.HasCount(1, backend.Opened);

        controller.Retry("c");
        Assert.IsTrue(controller.Result.IsRunning);
        Assert.HasCount(2, backend.Opened);
        Assert.AreEqual(0.25f, backend.Opened.Last().Source.Copies["c"].GainAtPlay);
        Assert.AreEqual(30, backend.Opened.Last().Source.Copies["c"].DelayAtPlay);
    }

    [TestMethod]
    public void ClosingDropsRunIntentAndIgnoresQueuedDeviceChanges()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("b", "B")]));
        var backend = new RecordingBackend();
        var controller = new SourceRouteController(devices, new AudioRouter(backend));
        controller.SetTargets([new("b")]);
        controller.Start();
        controller.Dispose();
        controller.Dispose();
        devices.Set(new("b", devices.Read().Active));
        Assert.IsFalse(controller.RunRequested);
        Assert.IsFalse(controller.Result.IsRunning);
        Assert.AreEqual(1, backend.Opened.Single().Source.DisposeCount);
        Assert.AreEqual(1, devices.DisposeCount);
    }

    [TestMethod]
    public void SwitchingAwayFromFailedSourceRetriesDesiredOutputsEvenWithReconnectDisabled()
    {
        var devices = new FakeCatalog(new("a", [new("a", "A"), new("b", "B"), new("c", "C")]));
        var backend = new RecordingBackend { FailingSourceId = "a" };
        using var controller = new SourceRouteController(devices, new AudioRouter(backend));
        controller.SetTargets([new("c", .25, 30)], autoReconnect: false);
        controller.Start();
        Assert.IsFalse(controller.Result.IsRunning);
        controller.Sources.Select("b");
        Assert.IsTrue(controller.Result.IsRunning);
        var recovered = backend.Opened.Last().Source.Copies["c"];
        Assert.AreEqual(.25f, recovered.GainAtPlay);
        Assert.AreEqual(30, recovered.DelayAtPlay);
    }

    private sealed class RecordingBackend : IAudioBackend
    {
        public string? FailingSourceId { get; init; }
        public List<(string Id, FakeSource Source)> Opened { get; } = [];
        public IAudioSource OpenSource(string id)
        {
            var source = new FakeSource { FailOnStart = id == FailingSourceId };
            Opened.Add((id, source));
            return source;
        }
    }

    private sealed class FakeCatalog(EndpointSnapshot snapshot) : IEndpointCatalog
    {
        public event EventHandler? Changed;
        public EndpointSnapshot Read() => snapshot;
        public void Set(EndpointSnapshot next)
        {
            snapshot = next;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }
}
