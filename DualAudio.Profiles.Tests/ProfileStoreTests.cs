using DualAudio.Profiles;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Profiles.Tests;

[TestClass]
public sealed partial class ProfileStoreTests
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"dualaudio-profiles-{Guid.NewGuid():N}");

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    public void FirstRunHasNoRoutesSelectedAndNoStartupSideEffects()
    {
        var state = new ProfileStore(_directory).State;

        Assert.AreEqual(SavedSourceMode.FollowWindows, state.LastRoute.SourceMode);
        Assert.IsNull(state.LastRoute.SourceEndpointId);
        Assert.IsTrue(state.LastRoute.Outputs.IsEmpty);
        Assert.IsTrue(state.LastRoute.AutoReconnect);
        Assert.IsFalse(state.Preferences.AutoStartRoute);
        Assert.IsFalse(state.Preferences.RunAtLogon);
        Assert.AreEqual(AppTheme.Dark, state.Preferences.Theme);
        Assert.IsTrue(state.Preferences.CloseToTray);
        Assert.IsTrue(state.Profiles.IsEmpty);
        Assert.IsNull(state.SelectedProfileId);
        Assert.IsFalse(Directory.Exists(_directory));
    }

    [TestMethod]
    public void RestartRestoresPinnedSourceMissingOutputsAndIndependentPreferences()
    {
        var store = new ProfileStore(_directory);
        var route = new SavedRoute(SavedSourceMode.Pinned, "source-id",
            [new("offline-headset", 0.35, 115), new("speakers", 1, 0)], false);
        var preferences = new AppPreferences(AppTheme.Light, true, false, false);
        store.SaveLastRoute(route);
        store.SavePreferences(preferences);

        var reloaded = new ProfileStore(_directory).State;
        Assert.AreEqual(preferences, reloaded.Preferences);
        Assert.AreEqual(SavedSourceMode.Pinned, reloaded.LastRoute.SourceMode);
        Assert.AreEqual("source-id", reloaded.LastRoute.SourceEndpointId);
        Assert.IsFalse(reloaded.LastRoute.AutoReconnect);
        CollectionAssert.AreEqual(route.Outputs.ToArray(), reloaded.LastRoute.Outputs.ToArray());
        Assert.AreEqual(1, reloaded.SchemaVersion);
    }

    [TestMethod]
    public void NamedPresetsCanBeCreatedEditedRenamedSelectedAndDeletedAfterRestart()
    {
        var store = new ProfileStore(_directory);
        var headphones = SavedRoute.Empty with { Outputs = [new("not-connected", 0.4, 30)] };
        var first = store.CreateProfile("Первый", headphones);
        var second = store.CreateProfile("Кино", SavedRoute.Empty);
        var quieter = headphones with { Outputs = [new("not-connected", 0.2, 60)] };
        store.UpdateProfile(first, quieter);
        store.RenameProfile(first, "Тихий");
        store.SelectProfile(first);
        store.SaveLastRoute(SavedRoute.Empty);

        store = new ProfileStore(_directory);
        Assert.AreEqual(first, store.State.SelectedProfileId);
        Assert.IsTrue(store.State.LastRoute.Outputs.IsEmpty);
        Assert.AreEqual("Тихий", store.State.Profiles.Single(p => p.Id == first).Name);
        store.SelectProfile(first);
        Assert.AreEqual(new SavedOutput("not-connected", 0.2, 60), store.State.LastRoute.Outputs.Single());
        store.DeleteProfile(second);
        store.DeleteProfile(first);

        var final = new ProfileStore(_directory).State;
        Assert.IsNull(final.SelectedProfileId);
        Assert.IsTrue(final.Profiles.IsEmpty);
        Assert.AreEqual(new SavedOutput("not-connected", 0.2, 60), final.LastRoute.Outputs.Single());
    }

    [TestMethod]
    [DataRow("{broken")]
    [DataRow("null")]
    [DataRow("{}")]
    [DataRow("""{"schemaVersion":1,"preferences":{"runAtLogon":true,"autoStartRoute":true},"profiles":[],"lastRoute":{"sourceMode":"pinned","sourceEndpointId":null,"outputs":[]}}""")]
    [DataRow("""{"schemaVersion":1,"preferences":{},"profiles":[],"selectedProfileId":null,"lastRoute":{"sourceMode":"followWindows","sourceEndpointId":null,"outputs":[{"endpointId":"x","gain":2}]}}""")]
    public void DamagedConfigOpensSafelyAndCanBeReplacedByAnExplicitSave(string damaged)
    {
        Directory.CreateDirectory(_directory);
        string file = Path.Combine(_directory, "settings.json");
        File.WriteAllText(file, damaged);
        var store = new ProfileStore(_directory);

        Assert.AreEqual(ProfileLoadStatus.Invalid, store.LoadStatus);
        Assert.IsFalse(store.State.Preferences.AutoStartRoute);
        Assert.IsFalse(store.State.Preferences.RunAtLogon);
        Assert.IsTrue(store.State.LastRoute.Outputs.IsEmpty);
        Assert.AreEqual(damaged, File.ReadAllText(file));
        store.SavePreferences(new(Theme: AppTheme.Light));

        var reloaded = new ProfileStore(_directory);
        Assert.AreEqual(ProfileLoadStatus.Loaded, reloaded.LoadStatus);
        Assert.AreEqual(AppTheme.Light, reloaded.State.Preferences.Theme);
    }

    [TestMethod]
    public void NewerVersionStartsWithSafeDefaultsWithoutDowngradingSavedData()
    {
        Directory.CreateDirectory(_directory);
        string file = Path.Combine(_directory, "settings.json");
        const string future = """{"schemaVersion":2,"futureRoutes":["unknown"]}""";
        File.WriteAllText(file, future);

        var store = new ProfileStore(_directory);
        Assert.AreEqual(ProfileLoadStatus.UnsupportedVersion, store.LoadStatus);
        Assert.IsFalse(store.State.Preferences.AutoStartRoute);
        Assert.ThrowsExactly<InvalidOperationException>(() => store.SaveLastRoute(SavedRoute.Empty));
        Assert.AreEqual(future, File.ReadAllText(file));
    }

    [TestMethod]
    public void FailedReplacementKeepsPreviouslyCommittedState()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Tests Windows sharing semantics.");
        var store = new ProfileStore(_directory);
        var original = new AppPreferences(AppTheme.Light);
        store.SavePreferences(original);
        using (File.Open(Path.Combine(_directory, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsExactly<IOException>(() => store.SavePreferences(original with { AutoStartRoute = true }));
        }
        Assert.AreEqual(original, store.State.Preferences);
        Assert.AreEqual(original, new ProfileStore(_directory).State.Preferences);
    }

    [TestMethod]
    public void InvalidNameOrRouteDoesNotReplaceTheSelectedProfile()
    {
        var store = new ProfileStore(_directory);
        var id = store.CreateProfile("Дом", SavedRoute.Empty);
        Assert.ThrowsExactly<ArgumentException>(() => store.CreateProfile(" дом ", SavedRoute.Empty));
        Assert.ThrowsExactly<ArgumentException>(() => store.RenameProfile(id, " "));
        Assert.ThrowsExactly<ArgumentException>(() => store.RenameProfile(id, null!));
        Assert.ThrowsExactly<ArgumentException>(() => store.UpdateProfile(id,
            new(SavedSourceMode.Pinned, "same", [new("same")])));
        Assert.ThrowsExactly<ArgumentException>(() => store.UpdateProfile(id,
            SavedRoute.Empty with { Outputs = [new("x", 0.1, 21)] }));
        Assert.ThrowsExactly<KeyNotFoundException>(() => store.SelectProfile(Guid.NewGuid()));
        var state = new ProfileStore(_directory).State;
        Assert.AreEqual("Дом", state.Profiles.Single().Name);
        Assert.AreEqual(id, state.SelectedProfileId);
        Assert.IsTrue(state.LastRoute.Outputs.IsEmpty);
    }
}
