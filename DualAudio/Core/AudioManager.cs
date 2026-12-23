using NAudio.CoreAudioApi;

namespace DualAudio.Core;

public sealed class AudioDeviceModel
{
    public required string Name { get; init; }
    public required string Id { get; init; }
    public override string ToString() => Name;
}

public static class AudioManager
{
    public static string? GetDefaultOutputId()
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
        using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return endpoint.ID;
    }

    public static List<AudioDeviceModel> GetActiveOutputDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        using var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        var result = new List<AudioDeviceModel>();
        foreach (var endpoint in endpoints)
        {
            using (endpoint) result.Add(new() { Id = endpoint.ID, Name = endpoint.FriendlyName });
        }
        return result;
    }
}
