using System.ComponentModel;
using System.Runtime.CompilerServices;
using DualAudio.Core;

namespace DualAudio;

public sealed class DeviceCardViewModel(string id, double gain, int delay, Action edited) : INotifyPropertyChanged
{
    private double _volume = gain * 100;
    private int _delay = delay;
    public string Id { get; set; } = id;
    public string Number { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Detail { get; set; }
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    public bool IsRunning { get; set; }
    public bool HasIssue { get; set; }
    public bool CanRetry { get; set; }
    public bool CanTest { get; set; }
    public string TestText { get; set; } = "Тихий тест";
    public IReadOnlyList<RenderEndpoint> Choices { get; set; } = [];
    public double Volume
    {
        get => _volume;
        set { if (_volume == value || !double.IsFinite(value)) return; _volume = Math.Clamp(value, 0, 100); Changed(); edited(); }
    }
    public int DelayMs
    {
        get => _delay;
        set { if (_delay == value) return; _delay = value; Changed(); edited(); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => Changed(string.Empty);
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
