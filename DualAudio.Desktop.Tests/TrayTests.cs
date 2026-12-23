using DualAudio.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Desktop.Tests;

[TestClass]
public sealed class TrayTests
{
    [TestMethod]
    public void TrayOffersStartOrStopBasedOnActualRouteStateAndOpensTheWindow()
    {
        var icon = new FakeIcon();
        List<string> actions = [];
        using var tray = new TrayService(icon, () => actions.Add("open"), () => actions.Add("start"),
            () => actions.Add("stop"), () => actions.Add("exit"));
        icon.Click(TrayCommand.Open);
        tray.SetRouteState(TrayRouteState.Stopped, false, "Нет выхода");
        icon.Click(TrayCommand.ToggleRoute);
        Assert.IsFalse(icon.CanToggle);
        tray.SetRouteState(TrayRouteState.Stopped, true, "Готов");
        icon.Click(TrayCommand.ToggleRoute);
        // A click is a request; it must not claim playback before confirmation.
        Assert.AreEqual("Начать", icon.Label);
        tray.SetRouteState(TrayRouteState.Playing, true, "Активно: 1");
        Assert.AreEqual("Остановить", icon.Label);
        Assert.AreEqual("Активно: 1", icon.Status);
        icon.Click(TrayCommand.ToggleRoute);
        CollectionAssert.AreEqual(new[] { "open", "start", "stop" }, actions);
    }

    [TestMethod]
    public void WaitingRouteOffersCancelWithoutClaimingPlaybackOrLaunchingAnotherRoute()
    {
        var icon = new FakeIcon();
        int starts = 0, stops = 0;
        using var tray = new TrayService(icon, () => {}, () => starts++, () => stops++, () => {});
        tray.SetRouteState(TrayRouteState.Waiting, true, "Ожидание устройства");
        Assert.AreEqual("Отменить", icon.Label);
        Assert.AreEqual("Ожидание устройства", icon.Status);
        icon.Click(TrayCommand.ToggleRoute);
        Assert.AreEqual(0, starts);
        Assert.AreEqual(1, stops);
    }

    [TestMethod]
    public void NormalCloseCanHideButExplicitExitAlwaysShutsDownOnlyOnce()
    {
        var icon = new FakeIcon();
        int exits = 0, opens = 0;
        TrayService? tray = null;
        tray = new TrayService(icon, () => opens++, () => {}, () => {}, () =>
        {
            Assert.IsFalse(tray!.ShouldHideOnClose(true));
            exits++;
        });
        Assert.IsTrue(tray.ShouldHideOnClose(true));
        Assert.IsFalse(tray.ShouldHideOnClose(false));
        icon.Click(TrayCommand.Exit);
        icon.Click(TrayCommand.Exit);
        icon.Click(TrayCommand.Open);
        tray.Dispose();
        tray.Dispose();
        icon.Click(TrayCommand.Open);
        Assert.AreEqual(1, exits);
        Assert.AreEqual(0, opens);
        Assert.AreEqual(1, icon.Disposals);
    }

    private sealed class FakeIcon : ITrayIcon
    {
        public event Action<TrayCommand>? Command;
        public bool CanToggle;
        public string? Label;
        public string? Status;
        public int Disposals;
        public void Click(TrayCommand command) => Command?.Invoke(command);
        public void Update(string toggleLabel, bool canToggle, string status) =>
            (Label, CanToggle, Status) = (toggleLabel, canToggle, status);
        public void Dispose() => Disposals++;
    }
}
