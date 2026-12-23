using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Routing.Tests;

[TestClass]
public sealed class TargetReconciliationTests
{
    [TestMethod]
    public void ReplacingOneSelectionChangesOnlyThatCopy()
    {
        var route = new TargetReconciler();
        var diff = route.Reconcile("source", ["keep", "new"], ["source", "keep", "old", "new"], ["keep", "old"]);
        CollectionAssert.AreEqual(new[] { "new" }, diff.Add.ToArray());
        CollectionAssert.AreEqual(new[] { "old" }, diff.Remove.ToArray());
    }

    [TestMethod]
    public void MissingChoiceRemainsVisibleAndOnlyTheSameIdReturns()
    {
        var route = new TargetReconciler();
        var missing = route.Reconcile("S", ["A", "B"], ["S", "A", "different"], ["A", "B"]);
        CollectionAssert.AreEqual(new[] { "B" }, missing.Remove.ToArray());
        Assert.IsEmpty(missing.Add);
        Assert.AreEqual(CopyPresence.Missing, missing.States["B"]);
        var back = route.Reconcile("S", ["A", "B"], ["S", "A", "b", "different"], ["A"]);
        CollectionAssert.AreEqual(new[] { "B" }, back.Add.ToArray());
        Assert.IsEmpty(back.Remove);
        Assert.AreEqual(CopyPresence.Attached, back.States["A"]);
    }

    [TestMethod]
    public void ReturnedOutputsWaitWhenReconnectIsDisabled_ExplicitRetryIsForOneIdOnly()
    {
        var route = new TargetReconciler();
        string[] selected = ["phones", "monitor"];
        route.Reconcile("S", selected, ["S"], [], autoReconnect: false);
        string[] present = ["S", "phones", "monitor", "other"];
        for (int i = 0; i < 2; i++)
        {
            var held = route.Reconcile("S", selected, present, [], autoReconnect: false);
            Assert.IsEmpty(held.Add);
            Assert.AreEqual(CopyPresence.AwaitingRetry, held.States["phones"]);
        }
        var retry = route.Reconcile("S", selected, present, [], autoReconnect: false, retryId: "PHONES");
        CollectionAssert.AreEqual(new[] { "phones" }, retry.Add.ToArray());
        var attached = route.Reconcile("S", selected, present, ["phones"], autoReconnect: false);
        Assert.IsEmpty(attached.Add);
        Assert.AreEqual(CopyPresence.Attached, attached.States["phones"]);
        Assert.AreEqual(CopyPresence.AwaitingRetry, attached.States["monitor"]);
    }

    [TestMethod]
    public void IgnoresDuplicateBlankAndSourceIds_EvenOnManualRetry()
    {
        var route = new TargetReconciler();
        var diff = route.Reconcile("S", ["s", "A", "a", " "], ["S", "A", " "], ["S"], retryId: "s");
        CollectionAssert.AreEqual(new[] { "A" }, diff.Add.ToArray());
        CollectionAssert.AreEqual(new[] { "S" }, diff.Remove.ToArray());
        Assert.AreEqual(CopyPresence.ExcludedSource, diff.States["S"]);
        Assert.HasCount(2, diff.States);
    }

    [TestMethod]
    public void FailedOpenIsNotRepeatedByUnrelatedNotifications_ButCanBeRetried()
    {
        var route = new TargetReconciler();
        string[] selected = ["good", "bad"];
        var first = route.Reconcile("S", selected, ["S", "good", "bad"], ["good"]);
        CollectionAssert.AreEqual(new[] { "bad" }, first.Add.ToArray());
        var failed = route.Reconcile("S", selected, ["S", "good", "bad", "unrelated"], ["good"]);
        Assert.IsEmpty(failed.Add);
        Assert.AreEqual(CopyPresence.AwaitingRetry, failed.States["bad"]);
        var retry = route.Reconcile("S", selected, ["S", "good", "bad"], ["good"], retryId: "bad");
        CollectionAssert.AreEqual(new[] { "bad" }, retry.Add.ToArray());
        route.Reconcile("S", selected, ["S", "good"], ["good"]);
        var returned = route.Reconcile("S", selected, ["S", "good", "bad"], ["good"]);
        CollectionAssert.AreEqual(new[] { "bad" }, returned.Add.ToArray());
    }
}
