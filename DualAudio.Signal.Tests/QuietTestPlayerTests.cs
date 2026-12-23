using DualAudio.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;

namespace DualAudio.Signal.Tests;

[TestClass]
public sealed class QuietTestPlayerTests
{
    [TestMethod]
    public async Task OnlyAnExplicitAdditionalOutputCanBePreviewedAndStopped()
    {
        var opened = new List<string>();
        Task FakeOutput(string id, ISampleProvider signal, CancellationToken token)
        {
            opened.Add(id);
            return Task.Delay(Timeout.Infinite, token);
        }
        using var player = new QuietTestPlayer(FakeOutput);
        Assert.IsEmpty(opened);
        await Assert.ThrowsAsync<ArgumentException>(() => player.PlayAsync("Source", "SOURCE", 1));
        await Assert.ThrowsAsync<ArgumentException>(() => player.PlayAsync("", "left", 1));
        Assert.IsEmpty(opened);
        var running = player.PlayAsync("Source", "left", .2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => player.PlayAsync("Source", "right", 1));
        player.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => running);
        CollectionAssert.AreEqual(new[] { "left" }, opened);
        var next = player.PlayAsync("Source", "right", .2);
        player.Dispose();
        await Assert.ThrowsAsync<OperationCanceledException>(() => next);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => player.PlayAsync("Source","left",1));
        CollectionAssert.AreEqual(new[] { "left", "right" }, opened);
    }
}
