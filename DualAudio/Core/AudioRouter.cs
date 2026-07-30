using System;
using System.Collections.Generic;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.CoreAudioApi;

namespace DualAudio.Core
{
    public class AudioRouter : IDisposable
    {
        private WasapiLoopbackCapture _capture;
        private List<WasapiOut> _outputs = new List<WasapiOut>();
        private List<BufferedWaveProvider> _buffers = new List<BufferedWaveProvider>();

        // Словарь для хранения контроллеров громкости по ID устройства
        private Dictionary<string, VolumeSampleProvider> _volumeProviders = new Dictionary<string, VolumeSampleProvider>();

        public void StartRouting(List<MMDevice> targetDevices)
        {
            StopRouting();

            _capture = new WasapiLoopbackCapture();

            using var enumerator = new MMDeviceEnumerator();
            var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            string defaultDeviceId = defaultDevice.ID;

            foreach (var device in targetDevices)
            {
                if (device == null || device.ID == defaultDeviceId) continue;

                var provider = new BufferedWaveProvider(_capture.WaveFormat)
                {
                    DiscardOnBufferOverflow = true,
                    BufferDuration = TimeSpan.FromMilliseconds(100)
                };
                _buffers.Add(provider);

                var volProvider = new VolumeSampleProvider(provider.ToSampleProvider())
                {
                    Volume = 1.0f // Громкость по умолчанию
                };
                _volumeProviders[device.ID] = volProvider;

                var output = new WasapiOut(device, AudioClientShareMode.Shared, false, 50);
                output.Init(volProvider); // на вывод звук с измененной громкостью
                _outputs.Add(output);
            }

            foreach (var output in _outputs)
            {
                output.Play();
            }

            _capture.DataAvailable += (s, e) =>
            {
                foreach (var buffer in _buffers)
                {
                    buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
                }
            };

            _capture.StartRecording();
        }

        // метод для изменения громкости
        public void SetVolume(MMDevice device, double volumePercent)
        {
            if (device == null) return;

            try
            {
                // 1. Управляем громкостью самого устройства в микшере Windows напрямую
                // Это сработает для Гарнитуры 1, даже если она устройство по умолчанию
                device.AudioEndpointVolume.MasterVolumeLevelScalar = (float)(volumePercent / 100.0);
            }
            catch
            {
                // Игнорируем возможные системные ограничения драйвера
            }

            // 2. Если устройство управляется через наш программный буфер, меняем громкость и там тоже
            if (_volumeProviders.TryGetValue(device.ID, out var provider))
            {
                provider.Volume = (float)(volumePercent / 100.0);
            }
        }

        public void StopRouting()
        {
            _capture?.StopRecording();
            _capture?.Dispose();
            _capture = null;

            foreach (var output in _outputs)
            {
                output.Stop();
                output.Dispose();
            }

            _outputs.Clear();
            _buffers.Clear();
            _volumeProviders.Clear();
        }

        public void Dispose() => StopRouting();
    }
}