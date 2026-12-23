using DualAudio.Desktop;
using DualAudio.Profiles;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace DualAudio.Desktop.Tests;

[TestClass]
public sealed class DesktopTests
{
    [TestMethod]
    public void FreshPreferencesHideOnCloseButNeverStartWindowsOrAudioAutomatically()
    {
        var preferences = new AppPreferences();
        Assert.IsTrue(preferences.CloseToTray);
        Assert.IsFalse(preferences.RunAtLogon);
        Assert.IsFalse(preferences.AutoStartRoute);
    }

    [TestMethod]
    public void UserCanEnableWindowsLaunchForAnExecutableWithSpacesWithoutStartingARoute()
    {
        var entry = new FakeEntry();
        var startup = new StartupService(entry, () => @"C:\Program Files\DualAudio\DualAudio.exe");
        Assert.IsNull(entry.Command);
        Assert.AreEqual(0, entry.Writes);
        startup.SetRunAtLogonFromUser(true, ProfileLoadStatus.Loaded, () => {});
        Assert.AreEqual("\"C:\\Program Files\\DualAudio\\DualAudio.exe\"", entry.Command);
        Assert.AreEqual(1, entry.Writes);
    }

    [TestMethod]
    [DataRow(@"some folder\DualAudio.exe")]
    [DataRow(@"C:\DualAudio.bat")]
    [DataRow("C:\\bad\" app.exe")]
    [DataRow("C:\\bad\r\napp.exe")]
    public void UnsafeOrNonExecutableLoginCommandsAreNeverRegistered(string path)
    {
        var entry = new FakeEntry();
        var startup = new StartupService(entry, () => path);
        Assert.ThrowsExactly<ArgumentException>(() => startup.SetRunAtLogonFromUser(true, ProfileLoadStatus.Loaded, () => {}));
        Assert.AreEqual(0, entry.Writes);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ExplicitChangeNeverTakesOverOrRemovesADifferentCommand(bool enabled)
    {
        var entry = new FakeEntry { Command = "\"C:\\Portable\\DualAudio.exe\" --other" };
        var startup = new StartupService(entry, () => @"C:\Installed\DualAudio.exe");
        Assert.ThrowsExactly<InvalidOperationException>(() => startup.SetRunAtLogonFromUser(enabled, ProfileLoadStatus.Loaded, () => {}));
        Assert.AreEqual("\"C:\\Portable\\DualAudio.exe\" --other", entry.Command);
        Assert.AreEqual(0, entry.Writes);
    }

    [TestMethod]
    public void FailedPreferenceSaveRestoresTheExactLoginEntryNotTheLastCheckboxValue()
    {
        const string previous = "\"C:\\INSTALLED\\DualAudio.exe\"";
        var entry = new FakeEntry { Command = previous };
        var startup = new StartupService(entry, () => @"C:\Installed\DualAudio.exe");
        Assert.ThrowsExactly<IOException>(() => startup.SetRunAtLogonFromUser(false, ProfileLoadStatus.Loaded, () =>
        {
            Assert.IsNull(entry.Command);
            throw new IOException("settings full");
        }));
        Assert.AreEqual(previous, entry.Command);

        // A stale JSON checkbox may claim disabled although the registry value already exists.
        int writes = entry.Writes;
        Assert.ThrowsExactly<IOException>(() => startup.SetRunAtLogonFromUser(true, ProfileLoadStatus.Loaded, () => throw new IOException("settings full")));
        Assert.AreEqual(previous, entry.Command);
        Assert.AreEqual(writes, entry.Writes);
    }

    [TestMethod]
    [DataRow(ProfileLoadStatus.Unavailable)]
    [DataRow(ProfileLoadStatus.UnsupportedVersion)]
    public void UnwritableProfileStoreNeverTouchesLoginEntry(ProfileLoadStatus status)
    {
        var entry = new FakeEntry();
        var startup = new StartupService(entry, () => @"C:\Installed\DualAudio.exe");
        Assert.ThrowsExactly<InvalidOperationException>(() => startup.SetRunAtLogonFromUser(true, status, () => Assert.Fail("Unexpected save")));
        Assert.AreEqual(0, entry.Reads + entry.Writes);
    }

    [TestMethod]
    public void RollbackLeavesACommandReplacedWhileSavingAlone()
    {
        var entry = new FakeEntry();
        var startup = new StartupService(entry, () => @"C:\Installed\DualAudio.exe");
        Assert.ThrowsExactly<InvalidOperationException>(() => startup.SetRunAtLogonFromUser(true, ProfileLoadStatus.Loaded, () =>
        {
            entry.Command = "replacement";
            throw new IOException("settings full");
        }));
        Assert.AreEqual("replacement", entry.Command);
        Assert.AreEqual(1, entry.Writes);
    }

    private sealed class FakeEntry : IStartupEntry
    {
        public string? Command;
        public int Reads, Writes;
        public string? Read() { Reads++; return Command; }
        public void Set(string command) { Command = command; Writes++; }
        public void Remove() { Command = null; Writes++; }
    }
}
