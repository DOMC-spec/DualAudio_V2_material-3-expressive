using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;

namespace DualAudio.Core
{
    public class AudioDeviceModel
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public MMDevice Device { get; set; }
        public override string ToString() => Name;
    }

    public static class AudioManager
    {
        public static List<AudioDeviceModel> GetActiveOutputDevices()
        {
            var enumerator = new MMDeviceEnumerator();

            // только активные устройства вывода
            var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

            return endpoints.Select(e => new AudioDeviceModel
            {
                Name = e.FriendlyName,
                Id = e.ID,
                Device = e
            }).ToList();
        }
    }
}