using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DualAudio;
using DualAudio.Core;
using DualAudio.Profiles;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length != 0 && (args.Length != 2 || args[0] != "--screenshots"))
            throw new ArgumentException("Usage: DualAudio.UiSmoke [--screenshots DIRECTORY]");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var temp = Directory.CreateTempSubdirectory("DualAudio-UiSmoke-");
        try { Verify(temp.FullName, args.Length == 2 ? args[1] : null); }
        finally { temp.Delete(true); app.Shutdown(); }
    }

    private static void Verify(string directory, string? screenshots)
    {
        VerifyColdStart(Path.Combine(directory, "cold"));
        var store = new ProfileStore(directory);
        var catalog = new DemoCatalog();
        var backend = new SilentBackend();
        int auditions = 0;
        var test = new QuietTestPlayer((_,_,_) => { auditions++; return Task.CompletedTask; });
        var w = new MainWindow(catalog, new AudioRouter(backend), store, test);
        var root = (Grid)w.FindName("Workspace");
        T Get<T>(string name) where T : FrameworkElement => (T)(w.FindName(name) ?? throw new Exception(name));
        void Layout(double width = 660, double height = 714)
        {
            root.Measure(new Size(width,height));
            root.Arrange(new Rect(0,0,width,height)); root.UpdateLayout();
            w.Dispatcher.Invoke(() => { },DispatcherPriority.ContextIdle);
            root.UpdateLayout();
        }
        void Click(string name) { Press(Get<Button>(name)); Layout(); }
        void Check(string name,bool value)
        {
            var c = Get<CheckBox>(name); c.IsChecked = value; c.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); Layout();
        }
        void Shot(string name)
        {
            if (screenshots == null) return;
            Directory.CreateDirectory(screenshots);
            var image = new RenderTargetBitmap(990,1071,144,144,PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(screenshots,name + ".png")); png.Save(file);
        }
        Layout();
        Expect(!Get<Button>("SyncButton").IsEnabled, "Route with no copies must not be startable.");
        Click("ShowAdd");
        var add = Get<ComboBox>("AddPicker");
        Expect(!add.Items.OfType<RenderEndpoint>().Any(x => x.Id == "source"),"Source offered as target.");
        SelectEndpoint(add,"phones"); Click("ConfirmAdd");
        Click("ShowAdd"); SelectEndpoint(add,"speaker"); Click("ConfirmAdd");
        var cards = Get<ItemsControl>("DevicesList");
        FrameworkElement Element(string control, int index = 0) => Descendants<FrameworkElement>(cards)
            .First(x => x.Name == control && ReferenceEquals(x.DataContext,cards.Items[index]));
        Layout();
        var slider = (Slider)Element("GainSlider");
        slider.Value = 64;
        ((Slider)Element("GainSlider",1)).Value = 82;
        var delay = (TextBox)Element("DelayBox",1);
        delay.Text = "45";
        delay.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,delay,null) { RoutedEvent = System.Windows.Input.Keyboard.LostKeyboardFocusEvent });
        Click("SyncButton");
        Expect(backend.Started == 1 && Get<TextBlock>("RouteStatus").Text == "Копирование: 2 из 2","Route UI didn't reflect actual successful copies.");
        Expect(auditions == 0,"Test played automatically.");
        Press((Button)Element("TestButton")); Layout();
        Expect(auditions == 1,"Explicit audition didn't use injected sink.");
        Shot("route-dark");
        Click("SettingsNav"); Check("Reconnect",false); Shot("settings-dark");
        Check("LightMode",true); Click("RouteNav"); Shot("route-light");
        Click("ProfilesNav"); Get<TextBox>("ProfileName").Text = "Вечер дома"; Click("NewPreset");
        Get<TextBox>("ProfileName").Text = "Совместный просмотр"; Click("NewPreset");
        Expect(store.State.Profiles.Length == 2,"Create profile didn't round trip.");
        var saved = store.State.LastRoute.Outputs;
        Expect(saved.Length == 2 && Math.Abs(saved[0].Gain-.64) < .001 && saved[1].DelayMs == 45,"Profile lost gain/delay.");
        Shot("profiles-light");
        Get<TextBox>("ProfileName").Text = "Кино вдвоём"; Click("RenamePreset");
        Click("ApplyPreset");
        Expect(Get<TextBlock>("RouteStatus").Text == "Остановлен","Profile selection must not start audio.");
        Click("SyncButton"); catalog.SpeakerAvailable = false; catalog.Refresh(); Layout();
        Expect(Get<TextBlock>("RouteStatus").Text == "Копирование: 1 из 2","A disconnected output stopped the healthy one.");
        Shot("disconnected-light");
        catalog.SpeakerAvailable = true; catalog.Refresh(); Layout();
        var retry = (Button)Element("RetryButton",1);
        Expect(retry.Visibility == Visibility.Visible,"Returned target lacks retry.");
        Press(retry); Layout();
        Expect(Get<TextBlock>("RouteStatus").Text == "Копирование: 2 из 2","Explicit retry didn't restore copy.");
        Click("SyncButton"); backend.FailSpeaker = true; Click("SyncButton");
        Expect(Get<TextBlock>("RouteStatus").Text == "Копирование: 1 из 2","Partial failure hidden.");
        Shot("partial-light");
        Click("SyncButton"); Click("ProfilesNav"); Click("DeletePreset"); Click("DeletePreset");
        Expect(store.State.Profiles.Length == 1,"Delete profile confirmation failed.");
        Click("RouteNav");
        var source = Get<ComboBox>("SourcePicker");
        source.SelectedValue = "tv"; Layout();
        Expect(Get<TextBlock>("SourceName").Text == "Телевизор","Pinned source selection was lost.");
        catalog.DefaultId = "phones"; catalog.Refresh(); Layout();
        Expect(Get<TextBlock>("SourceName").Text == "Телевизор","Changing Windows default replaced a pinned source.");
        source.SelectedIndex = 0; Layout();
        Expect(Get<TextBlock>("SourceName").Text == "Беспроводные наушники","Follow Windows did not resolve the new default.");
        Layout(460,410);
        Expect(Get<ScrollViewer>("BodyScroll").ScrollableHeight > 0,"No scrolling at compact size.");
        w.Close();
        Expect(auditions == 1,"Unexpected extra audition.");
        Console.WriteLine("PASS: WPF saved cold-start/opt-out/reconnect, route/add/gain/delay/test/start/stop, partial failure, hotplug/retry, profiles, themes and compact scrolling; synthetic endpoints only.");
    }

    private static void VerifyColdStart(string directory)
    {
        foreach (var (optIn, reconnect, waitForPin) in new[] {
            (true, true, true), (true, true, false), (true, false, false), (false, true, true) })
        {
            var store = new ProfileStore(directory);
            store.SavePreferences(new(AutoStartRoute: optIn));
            store.SaveLastRoute(new(SavedSourceMode.Pinned, waitForPin ? "speaker" : "source",
                [new(waitForPin ? "phones" : "speaker")], reconnect));
            var catalog = new DemoCatalog { SpeakerAvailable = false };
            var backend = new SilentBackend();
            var w = new MainWindow(catalog, new AudioRouter(backend), store,
                new QuietTestPlayer((_,_,_) => throw new Exception("Unexpected audition")));
            var toggle = (Button)w.FindName("SyncButton");
            Expect(backend.Started == 0, "A missing saved endpoint opened the audio route.");
            Expect((string)toggle.Content == (optIn ? "Отменить" : "Начать"), "Cold start lost saved route intent.");
            catalog.SpeakerAvailable = true;
            catalog.Refresh();
            Expect(backend.Started == (optIn && reconnect ? 1 : 0), "Cold start ignored opt-in or reconnection policy.");
            w.Close();
        }
    }

    private static void Press(Button b)
    {
        Expect(b.IsEnabled,"Disabled control: " + b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
    }
    private static void SelectEndpoint(ComboBox c,string id) => c.SelectedItem = c.Items.OfType<RenderEndpoint>().Single(x => x.Id == id);
    private static void Expect(bool condition,string message) { if (!condition) throw new Exception(message); }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T t) yield return t;
            foreach(var d in Descendants<T>(child)) yield return d;
        }
    }
}

internal sealed class DemoCatalog : IEndpointCatalog
{
    public string DefaultId { get; set; } = "source";
    public bool SpeakerAvailable { get; set; } = true;
    public EndpointSnapshot Read()
    {
        var outputs = new List<RenderEndpoint> { new("source","Студийные мониторы"),new("phones","Беспроводные наушники"),new("tv","Телевизор") };
        if (SpeakerAvailable) outputs.Add(new("speaker","Акустика у окна"));
        return new(DefaultId,outputs);
    }
    public event EventHandler? Changed;
    public void Refresh() => Changed?.Invoke(this,EventArgs.Empty);
    public void Dispose() { }
}

internal sealed class SilentBackend : IAudioBackend
{
    public bool FailSpeaker { get; set; }
    public int Started { get; private set; }
    public IAudioSource OpenSource(string id) => new Source(this);
    private sealed class Source(SilentBackend backend) : IAudioSource
    {
        public event AudioPacketHandler? DataAvailable { add { } remove { } }
        public IAudioCopy OpenCopy(string id) => id == "speaker" && backend.FailSpeaker
            ? throw new IOException("Устройство занято другим приложением.") : new Copy();
        public void Start() => backend.Started++;
        public void Dispose() { }
    }
    private sealed class Copy : IAudioCopy
    {
        public void SetGain(float gain) { }
        public void SetDelay(int milliseconds) { }
        public void Play() { }
        public void Write(ReadOnlySpan<byte> data) { }
        public void Dispose() { }
    }
}
