using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DualAudio.Core;

public sealed class WasapiAudioBackend : IAudioBackend
{
    public IAudioSource OpenSource(string id)
    {
        var device = OpenRenderDevice(id);
        try { return new Source(device); }
        catch { device.Dispose(); throw; }
    }

    internal static MMDevice OpenRenderDevice(string id)
    {
        using var devices = new MMDeviceEnumerator();
        var device = devices.GetDevice(id);
        try
        {
            if (!AudioRouter.IdComparer.Equals(id, device.ID) || device.DataFlow != DataFlow.Render || device.State != DeviceState.Active)
                throw new InvalidOperationException("Выход сейчас недоступен.");
            return device;
        }
        catch { device.Dispose(); throw; }
    }

    private sealed class Source : IAudioSource, IAudioStreamLifetime
    {
        private readonly MMDevice _device;
        private readonly WasapiRecorder _recorder;
        private byte[] _silence = [];
        public event AudioPacketHandler? DataAvailable;
        public event Action<Exception?>? Stopped;
        private void OnStopped(object? sender, StoppedEventArgs e) => Stopped?.Invoke(e.Exception);

        public Source(MMDevice device)
        {
            _device = device;
            _recorder = new WasapiRecorderBuilder().WithDevice(device).WithLoopbackCapture().Build();
            _recorder.RecordingStopped += OnStopped;
            _recorder.DataAvailable += (data, flags, _, _) =>
            {
                if ((flags & AudioClientBufferFlags.Silent) == 0) DataAvailable?.Invoke(data);
                else
                {
                    if (_silence.Length < data.Length) _silence = new byte[data.Length];
                    DataAvailable?.Invoke(_silence.AsSpan(0, data.Length));
                }
            };
        }

        public IAudioCopy OpenCopy(string targetId)
        {
            var device = OpenRenderDevice(targetId);
            try { return new Copy(device, _recorder.WaveFormat); }
            catch { device.Dispose(); throw; }
        }

        public void Start() => _recorder.StartRecording();
        public void Dispose()
        {
            _recorder.RecordingStopped -= OnStopped;
            try { _recorder.Dispose(); }
            finally { _device.Dispose(); }
        }
    }

    private sealed class Copy : IAudioCopy, IAudioStreamLifetime
    {
        private readonly MMDevice _device;
        private readonly BufferedWaveProvider _buffer;
        private readonly CompensationDelayProvider _delay;
        private readonly VolumeSampleProvider _gain;
        private readonly WasapiPlayer _player;
        public event Action<Exception?>? Stopped;
        private void OnStopped(object? sender, StoppedEventArgs e) => Stopped?.Invoke(e.Exception);

        public Copy(MMDevice device, WaveFormat captureFormat)
        {
            _device = device;
            var format = captureFormat is WaveFormatExtensible ext ? ext.ToStandardWaveFormat() : captureFormat;
            _buffer = new BufferedWaveProvider(format, TimeSpan.FromMilliseconds(100)) { DiscardOnBufferOverflow = true };
            _delay = new CompensationDelayProvider(_buffer.ToSampleProvider());
            _gain = new VolumeSampleProvider(_delay) { Volume = 0 };
            _player = new WasapiPlayerBuilder().WithDevice(device).WithSharedMode().WithPollingSync().WithLatency(50).Build();
            try { _player.Init(_gain.ToWaveProvider()); }
            catch { _player.Dispose(); throw; }
            _player.PlaybackStopped += OnStopped;
        }

        public void Play() => _player.Play();
        public void SetGain(float gain) => _gain.Volume = gain;
        public void SetDelay(int milliseconds) => _delay.DelayMilliseconds = milliseconds;
        public void Write(ReadOnlySpan<byte> data) => _buffer.AddSamples(data);
        public void Dispose()
        {
            _player.PlaybackStopped -= OnStopped;
            try { _player.Dispose(); }
            finally { _device.Dispose(); }
        }
    }
}
