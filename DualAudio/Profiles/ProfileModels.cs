using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace DualAudio.Profiles;

public enum SavedSourceMode { FollowWindows, Pinned }
public enum ProfileLoadStatus { Missing, Loaded, Invalid, Unavailable, UnsupportedVersion }
public enum AppTheme { Dark, Light }

public sealed record AppPreferences(AppTheme Theme = AppTheme.Dark, bool RunAtLogon = false,
    bool AutoStartRoute = false, bool CloseToTray = true);

public sealed record SavedOutput(string EndpointId, double Gain = 1, int DelayMs = 0);

public sealed record SavedRoute(SavedSourceMode SourceMode, string? SourceEndpointId,
    ImmutableArray<SavedOutput> Outputs, bool AutoReconnect = true)
{
    public static SavedRoute Empty { get; } = new(SavedSourceMode.FollowWindows, null, []);
}

public sealed record NamedProfile(Guid Id, string Name, SavedRoute Route);

public sealed record ProfileState([property: JsonRequired] int SchemaVersion,
    AppPreferences Preferences, SavedRoute LastRoute, Guid? SelectedProfileId,
    ImmutableArray<NamedProfile> Profiles)
{
    public const int CurrentVersion = 1;
    public static ProfileState Empty { get; } = new(CurrentVersion, new(), SavedRoute.Empty, null, []);
}
