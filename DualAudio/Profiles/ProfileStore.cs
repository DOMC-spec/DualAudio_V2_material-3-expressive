using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DualAudio.Profiles;

/// <summary>Local profile store. Use one instance on the UI thread; reads never start audio or register startup.</summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private readonly string _directory;
    private string SettingsPath => Path.Combine(_directory, "settings.json");
    public ProfileState State { get; private set; } = ProfileState.Empty;

    public ProfileLoadStatus LoadStatus { get; private set; }

    public ProfileStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DualAudio")) { }

    public ProfileStore(string directory)
    {
        _directory = Path.GetFullPath(directory);
        try
        {
            using var stream = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var version) &&
                version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int number) &&
                number > ProfileState.CurrentVersion)
            {
                LoadStatus = ProfileLoadStatus.UnsupportedVersion;
                return;
            }
            var state = root.Deserialize<ProfileState>(Json);
            if (state is null || state.SchemaVersion != ProfileState.CurrentVersion || !IsValid(state))
            {
                LoadStatus = ProfileLoadStatus.Invalid;
                return;
            }
            State = state;
            LoadStatus = ProfileLoadStatus.Loaded;
        }
        catch (FileNotFoundException) { LoadStatus = ProfileLoadStatus.Missing; }
        catch (DirectoryNotFoundException) { LoadStatus = ProfileLoadStatus.Missing; }
        catch (JsonException) { LoadStatus = ProfileLoadStatus.Invalid; }
        catch (IOException) { LoadStatus = ProfileLoadStatus.Unavailable; }
        catch (UnauthorizedAccessException) { LoadStatus = ProfileLoadStatus.Unavailable; }
    }

    public void SavePreferences(AppPreferences preferences) => Save(State with { Preferences = preferences });
    public void SaveLastRoute(SavedRoute route) => Save(State with { LastRoute = route });

    public Guid CreateProfile(string name, SavedRoute route)
    {
        var profile = new NamedProfile(Guid.NewGuid(), name?.Trim() ?? string.Empty, route);
        Save(State with { Profiles = State.Profiles.Add(profile), SelectedProfileId = profile.Id, LastRoute = route });
        return profile.Id;
    }

    public void UpdateProfile(Guid id, SavedRoute route)
    {
        int i = IndexOf(id);
        Save(State with
        {
            Profiles = State.Profiles.SetItem(i, State.Profiles[i] with { Route = route }),
            LastRoute = State.SelectedProfileId == id ? route : State.LastRoute
        });
    }

    public void RenameProfile(Guid id, string name)
    {
        int i = IndexOf(id);
        Save(State with { Profiles = State.Profiles.SetItem(i, State.Profiles[i] with { Name = name?.Trim() ?? string.Empty }) });
    }

    public void SelectProfile(Guid id) =>
        Save(State with { SelectedProfileId = id, LastRoute = State.Profiles[IndexOf(id)].Route });

    public void DeleteProfile(Guid id) =>
        Save(State with
        {
            Profiles = State.Profiles.RemoveAt(IndexOf(id)),
            SelectedProfileId = id == State.SelectedProfileId ? null : State.SelectedProfileId
        });

    private int IndexOf(Guid id)
    {
        for (int i = 0; i < State.Profiles.Length; i++)
            if (State.Profiles[i].Id == id) return i;
        throw new KeyNotFoundException($"Unknown profile: {id}");
    }

    private static bool IsValid(ProfileState state)
    {
        if (state.Preferences is null || !Enum.IsDefined(state.Preferences.Theme) ||
            !IsValidRoute(state.LastRoute) || state.Profiles.IsDefault) return false;

        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in state.Profiles)
        {
            if (profile is null || profile.Id == Guid.Empty || !ids.Add(profile.Id) ||
                string.IsNullOrWhiteSpace(profile.Name) || !names.Add(profile.Name.Trim()) ||
                !IsValidRoute(profile.Route)) return false;
        }
        return state.SelectedProfileId is null || ids.Contains(state.SelectedProfileId.Value);
    }

    private static bool IsValidRoute(SavedRoute? route)
    {
        if (route is null || !Enum.IsDefined(route.SourceMode) || route.Outputs.IsDefault) return false;
        if (route.SourceMode == SavedSourceMode.Pinned
            ? string.IsNullOrWhiteSpace(route.SourceEndpointId)
            : route.SourceEndpointId is not null) return false;

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (route.SourceEndpointId is not null) ids.Add(route.SourceEndpointId);
        return route.Outputs.All(output => output != null && !string.IsNullOrWhiteSpace(output.EndpointId) &&
            ids.Add(output.EndpointId) && double.IsFinite(output.Gain) && output.Gain is >= 0 and <= 1 &&
            output.DelayMs is >= 0 and <= 500 && output.DelayMs % 5 == 0);
    }

    private void Save(ProfileState next)
    {
        if (LoadStatus is ProfileLoadStatus.UnsupportedVersion or ProfileLoadStatus.Unavailable)
            throw new InvalidOperationException("Исходный файл настроек недоступен или создан более новой версией.");
        if (!IsValid(next)) throw new ArgumentException("Недопустимые параметры профиля или маршрута.");
        try { WriteAtomically(next); }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException("Отказано в доступе к файлу настроек.", ex);
        }
        State = next;
        LoadStatus = ProfileLoadStatus.Loaded;
    }

    private void WriteAtomically(ProfileState next)
    {
        Directory.CreateDirectory(_directory);
        string temporary = Path.Combine(_directory, $"settings.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, next, Json);
                stream.Flush(flushToDisk: true);
            }
            if (LoadStatus == ProfileLoadStatus.Invalid && File.Exists(SettingsPath))
                File.Replace(temporary, SettingsPath, Path.Combine(_directory, $"settings.{Guid.NewGuid():N}.bad.json"));
            else
                File.Move(temporary, SettingsPath, overwrite: true);
        }
        finally
        {
            // Cleanup must not hide a failed replacement or report failure after a successful one.
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
