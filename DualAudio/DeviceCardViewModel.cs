using System.Collections.Generic;
using DualAudio.Core;

namespace DualAudio
{
    public class DeviceCardViewModel
    {
        public string Title { get; set; }

        // Список всех устройств для выпадающего меню
        public List<AudioDeviceModel> AvailableDevices { get; set; }

        // Текущее выбранное устройство
        public AudioDeviceModel SelectedDevice { get; set; }

        // Значение громкости (по умолчанию 100%)
        public double Volume { get; set; } = 100;
    }
}