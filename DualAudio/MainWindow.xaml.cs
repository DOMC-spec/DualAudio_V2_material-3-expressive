using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DualAudio.Core;
using DualAudio.Desktop;
using DualAudio.Profiles;

namespace DualAudio;

public partial class MainWindow : Window
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
    private readonly ObservableCollection<DeviceCardViewModel> _cards = [];
    private readonly Dictionary<string,string> _names = new(Ids);
    private readonly SourceRouteController _route;
    private readonly QuietTestPlayer _test;
    private readonly ProfileStore _store;
    private StartupService? _startup;
    private TrayService? _tray;
    private readonly DispatcherTimer _saveTimer;
    private bool _refreshing, _loading, _closed, _allowReconnect, _pendingSave;
    private string? _testing, _testSource;
    private readonly record struct SourceOption(string? Id, string Name);

    public MainWindow() : this(new WindowsEndpointCatalog(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher)),
        new AudioRouter(), new ProfileStore(), new QuietTestPlayer(), desktop: true) { }

    // The smoke harness injects only synthetic endpoints/audio and a temporary store; never constructs a tray or startup entry.
    public MainWindow(IEndpointCatalog endpoints, AudioRouter router, ProfileStore store, QuietTestPlayer test, bool desktop = false)
    {
        InitializeComponent();
        _store = store;
        _test = test;
        _route = new(endpoints, router);
        _saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_,_) => FlushRoute(), Dispatcher);
        _saveTimer.Stop();
        DevicesList.ItemsSource = _cards;
        if (desktop)
        {
            Height = Math.Min(Height,SystemParameters.WorkArea.Height);
            _startup = StartupService.CreateWindows();
            try { _tray = TrayService.CreateWindows(OpenWindow, StartRoute, StopRoute, Close); }
            catch (Exception ex) { Notify("Трей недоступен: " + ex.Message); }
        }
        else DemoMark.Visibility = Visibility.Visible;
        _route.Changed += RouteChanged;
        LoadRoute(store.State.LastRoute);
        ApplyPreferences();
        RefreshProfiles(store.State.SelectedProfileId);
        ShowPage(0);
        if (store.LoadStatus is not (ProfileLoadStatus.Loaded or ProfileLoadStatus.Missing))
            Notify(store.LoadStatus == ProfileLoadStatus.Invalid ? "Файл настроек повреждён. Загружены исходные настройки." : "Файл настроек недоступен или создан более новой версией. Изменения не будут сохранены.");
        // The persisted route has already been validated. Keep the saved intent across cold-start
        // device discovery; the controller alone decides whether any copy is safe to open.
        if (store.State.Preferences.AutoStartRoute && _cards.Count != 0) _route.Start();
    }

    private void LoadRoute(SavedRoute saved)
    {
        _loading = true;
        try
        {
            _test.Cancel();
            // Applying a profile is never an implicit audio start; stop the old intent before replacing several endpoints.
            if (_route.RunRequested) _route.Stop();
            _cards.Clear();
            _allowReconnect = saved.AutoReconnect;
            Reconnect.IsChecked = _allowReconnect;
            foreach (var o in saved.Outputs) _cards.Add(NewCard(o.EndpointId,o.Gain,o.DelayMs));
            _route.Sources.Select(saved.SourceMode == SavedSourceMode.Pinned ? saved.SourceEndpointId : null);
            SetTargets();
        }
        finally { _loading = false; }
        RefreshRoute();
    }

    private DeviceCardViewModel NewCard(string id, double gain, int delay) => new(id, gain, delay, Edited);
    private void SetTargets() => _route.SetTargets(_cards.Select(c => new RouteTarget(c.Id,c.Volume / 100,c.DelayMs)),_allowReconnect);
    private void Edited()
    {
        if (_refreshing || _loading || _closed) return;
        try { SetTargets(); RefreshRoute(); ScheduleSave(); }
        catch (Exception ex) { Notify(ex.Message); }
    }

    private void RouteChanged(object? sender, EventArgs e)
    {
        if (_loading || _closed) return;
        if (_testing != null && (!Ids.Equals(_testSource, _route.Sources.Source?.Id) ||
            !_route.Sources.Snapshot.Active.Any(x => Ids.Equals(x.Id,_testing)))) _test.Cancel();
        RefreshRoute();
    }

    private bool CanStart() => _route.Sources.Source is { } source && _cards.Any(c =>
        !Ids.Equals(c.Id,source.Id) && _route.Sources.Snapshot.Active.Any(e => Ids.Equals(e.Id,c.Id)));

    private void RefreshRoute()
    {
        if (_closed || _refreshing) return;
        _refreshing = true;
        try
        {
            var sources = _route.Sources;
            var active = sources.Snapshot.Active;
            foreach (var item in active) _names[item.Id] = item.Name;
            string Name(string id) => _names.GetValueOrDefault(id) ?? $"Устройство …{id[^Math.Min(id.Length,8)..]}";
            var picks = active.Where(e => !_cards.Any(c => Ids.Equals(c.Id,e.Id)) || Ids.Equals(e.Id,sources.PinnedId))
                .Select(e => new SourceOption(e.Id, "Закрепить: " + e.Name)).Prepend(new(null,"Следовать Windows")).ToList();
            if (sources.PinnedId is { } pin && !picks.Any(p => Ids.Equals(p.Id,pin)))
                picks.Add(new(pin,"Закреплено: " + Name(pin)));
            UpdateOptions(SourcePicker,picks,picks.First(p => Ids.Equals(p.Id,sources.PinnedId)));
            SourceName.Text = sources.Source?.Name ?? (sources.PinnedId is { } p ? Name(p) + " · недоступно" : "Источник не найден");
            SourceName.ToolTip = sources.Snapshot.Error ?? SourceName.Text;
            var candidates = sources.Snapshot.CopyCandidates(sources.PinnedId).ToArray();
            var free = candidates.Where(e => !_cards.Any(c => Ids.Equals(c.Id,e.Id))).ToArray();
            var previous = (AddPicker.SelectedItem as RenderEndpoint)?.Id;
            UpdateOptions(AddPicker,free,free.FirstOrDefault(e => Ids.Equals(e.Id,previous)) ?? free.FirstOrDefault());
            ShowAdd.IsEnabled = free.Length > 0;
            if (free.Length == 0) AddPanel.Visibility = Visibility.Collapsed;
            EmptyCard.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var result = _route.Result;
            foreach (var c in _cards)
            {
                var choices = candidates.Where(e => !_cards.Any(other => other != c && Ids.Equals(other.Id,e.Id))).ToList();
                if (!choices.Any(e => Ids.Equals(c.Id,e.Id))) choices.Insert(0,new(c.Id,Name(c.Id)));
                if (!choices.SequenceEqual(c.Choices)) c.Choices = choices;
                c.Number = (_cards.IndexOf(c) + 1).ToString("00");
                var state = result.Targets.FirstOrDefault(t => Ids.Equals(t.Id,c.Id));
                bool present = active.Any(e => Ids.Equals(e.Id,c.Id));
                bool isSource = Ids.Equals(c.Id,sources.Source?.Id);
                c.IsRunning = state?.State == TargetState.Running;
                c.HasIssue = !present || isSource || state?.State is TargetState.Failed or TargetState.AwaitingRetry;
                c.CanRetry = _route.RunRequested && !isSource && present && (state?.State is TargetState.Failed or TargetState.AwaitingRetry);
                c.Status = isSource ? "Источник" : !present ? "Нет связи" : c.IsRunning ? "Играет" :
                    state?.State == TargetState.Failed ? "Ошибка" : state?.State == TargetState.AwaitingRetry ? "Ожидает" : "Готов";
                c.Detail = isSource ? "Этот выход стал источником. Копирование в него исключено." :
                    !present ? "Устройство отключено. Выбор и параметры сохранены." :
                    state?.State == TargetState.Failed ? state.Error ?? "Не удалось открыть выход." : null;
                c.CanTest = !isSource && present && sources.Source != null && (_testing == null || Ids.Equals(c.Id,_testing));
                c.TestText = Ids.Equals(_testing,c.Id) ? "Отмена теста" : "Тихий тест";
                c.Refresh();
            }
            int count = result.Targets.Count(t => t.State == TargetState.Running);
            string status = result.IsRunning ? $"Копирование: {count} из {_cards.Count}" :
                result.Error ?? sources.Snapshot.Error ?? (sources.Source == null ? "Источник недоступен" : _cards.Count == 0 ? "Добавьте выход для запуска" : "Остановлен");
            var trayState = result.IsRunning ? TrayRouteState.Playing : _route.RunRequested ? TrayRouteState.Waiting : TrayRouteState.Stopped;
            if (trayState == TrayRouteState.Waiting && sources.Source != null)
            {
                if (result.Targets.Any(t => t.State == TargetState.AwaitingRetry)) status = "Ожидание ручного повтора";
                else if (result.Targets.Count > 0 && result.Targets.All(t => t.State == TargetState.Missing))
                    status = "Ожидание подключения выбранных выходов";
            }
            RouteStatus.Text = status;
            SyncButton.Content = trayState.ToggleLabel();
            SyncButton.IsEnabled = _route.RunRequested || CanStart();
            _tray?.SetRouteState(trayState,SyncButton.IsEnabled,status);
        }
        finally { _refreshing = false; }
    }

    private static void UpdateOptions<T>(ComboBox box,IReadOnlyList<T> items,T? selection)
    {
        if (box.ItemsSource is not IEnumerable<T> old || !old.SequenceEqual(items)) box.ItemsSource = items;
        if (!Equals(box.SelectedItem,selection)) box.SelectedItem = selection;
    }

    private void ChooseSource(object sender,SelectionChangedEventArgs e)
    {
        if (_refreshing || _loading || SourcePicker.SelectedItem is not SourceOption source) return;
        _test.Cancel();
        _route.Sources.Select(source.Id);
        ScheduleSave();
    }
    private void ToggleAdd(object sender,RoutedEventArgs e)
    {
        AddPanel.Visibility = AddPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (AddPanel.Visibility == Visibility.Visible) AddPicker.Focus();
    }
    private void AddOutput(object sender,RoutedEventArgs e)
    {
        if (AddPicker.SelectedItem is not RenderEndpoint add || Ids.Equals(add.Id,_route.Sources.Source?.Id) || _cards.Any(c => Ids.Equals(c.Id,add.Id))) return;
        _cards.Add(NewCard(add.Id,1,0)); AddPanel.Visibility = Visibility.Collapsed; Edited();
    }
    private void ReplaceOutput(object sender,SelectionChangedEventArgs e)
    {
        if (_refreshing || _loading || sender is not ComboBox { DataContext: DeviceCardViewModel card, SelectedItem: RenderEndpoint item } ||
            Ids.Equals(card.Id,item.Id) || !_cards.Contains(card) || _cards.Any(c => Ids.Equals(c.Id,item.Id)) ||
            !_route.Sources.Snapshot.CopyCandidates(_route.Sources.PinnedId).Any(c => Ids.Equals(c.Id,item.Id))) return;
        _test.Cancel(); card.Id = item.Id; Edited();
    }
    private void RemoveOutput(object sender,RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not DeviceCardViewModel c) return;
        if (Ids.Equals(_testing,c.Id)) _test.Cancel();
        _cards.Remove(c); Edited();
    }
    private void RetryOutput(object sender,RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is DeviceCardViewModel c && c.CanRetry) _route.Retry(c.Id);
    }

    private void ResetDelay(object sender,RoutedEventArgs e) { if (((Button)sender).DataContext is DeviceCardViewModel c) c.DelayMs = 0; }
    private void DelayKey(object sender,KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down && ((TextBox)sender).DataContext is DeviceCardViewModel card)
        {
            card.DelayMs = Math.Clamp(card.DelayMs + (e.Key == Key.Up ? 5 : -5), 0, 500);
            ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        ApplyDelay((TextBox)sender); e.Handled = true;
    }
    private void DelayLostFocus(object sender,KeyboardFocusChangedEventArgs e) => ApplyDelay((TextBox)sender);
    private void ApplyDelay(TextBox box)
    {
        if (_loading || _refreshing || _closed || box.DataContext is not DeviceCardViewModel c || !_cards.Contains(c)) return;
        if (int.TryParse(box.Text,out var value) && value is >= 0 and <= 500 && value % 5 == 0) c.DelayMs = value;
        else Notify("Укажите задержку от 0 до 500 мс с шагом 5 мс. Сохранено прежнее значение.");
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
    }
    private async void PlayTest(object sender,RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not DeviceCardViewModel c || !c.CanTest) return;
        if (_testing != null) { _test.Cancel(); return; }
        _testing = c.Id; _testSource = _route.Sources.Source?.Id;
        RefreshRoute();
        try { await _test.PlayAsync(_testSource,c.Id,c.Volume / 100); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_closed) Notify("Тест не выполнен: " + ex.Message); }
        finally { _testing = _testSource = null; RefreshRoute(); }
    }

    private void ToggleRoute(object sender,RoutedEventArgs e) { if (_route.RunRequested) StopRoute(); else StartRoute(); }
    private void StartRoute() { if (CanStart()) _route.Start(); }
    private void StopRoute() { _test.Cancel(); _route.Stop(); }
    internal void OpenWindow() { if (_closed) return; Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }

    private void Navigate(object sender,RoutedEventArgs e) => ShowPage(int.Parse((string)((Button)sender).Tag));
    private void ShowPage(int index)
    {
        UIElement[] pages = [RoutePage,ProfilesPage,SettingsPage]; Button[] buttons = [RouteNav,ProfilesNav,SettingsNav];
        for (int i=0;i<pages.Length;i++)
        {
            pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            buttons[i].SetResourceReference(BackgroundProperty,i == index ? "Tonal" : "Canvas");
        }
        PageTitle.Text = new[] { "Аудиомаршрут","Профили","Настройки" }[index];
        BodyScroll.ScrollToTop();
    }
    private void Notify(string message) { Notice.Text = message; Notice.Visibility = Visibility.Visible; }
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_tray?.ShouldHideOnClose(_store.State.Preferences.CloseToTray) == true)
        { e.Cancel = true; Hide(); }
    }
    protected override void OnClosed(EventArgs e)
    {
        _closed = true; _saveTimer.Stop(); FlushRoute();
        _route.Changed -= RouteChanged;
        try { _test.Dispose(); _route.Dispose(); }
        finally { _tray?.Dispose(); base.OnClosed(e); }
    }
}
