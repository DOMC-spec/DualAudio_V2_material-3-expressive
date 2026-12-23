using System.Windows;
using System.Windows.Controls;
using DualAudio.Profiles;

namespace DualAudio;

public partial class MainWindow
{
    private Guid? _confirmDelete;
    private SavedRoute CurrentRoute() => new(_route.Sources.PinnedId == null ? SavedSourceMode.FollowWindows : SavedSourceMode.Pinned,
        _route.Sources.PinnedId, [.. _cards.Select(c => new SavedOutput(c.Id,c.Volume / 100,c.DelayMs))], _allowReconnect);
    private void ScheduleSave()
    {
        if (_loading || _closed) return;
        _pendingSave = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }
    private void FlushRoute()
    {
        _saveTimer.Stop();
        if (!_pendingSave) return;
        try { _store.SaveLastRoute(CurrentRoute()); _pendingSave = false; }
        catch (Exception ex) { Notify("Маршрут не сохранён: " + ex.Message); }
    }

    private void ApplyPreferences()
    {
        var p = _store.State.Preferences;
        Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("/DualAudio;component/UI/" + (p.Theme == AppTheme.Light ? "Light" : "Dark") + ".xaml", UriKind.Relative) };
        LightMode.IsChecked = p.Theme == AppTheme.Light;
        CloseTray.IsChecked = p.CloseToTray; RunAtLogon.IsChecked = p.RunAtLogon; AutoRoute.IsChecked = p.AutoStartRoute;
    }
    private void ReconnectClick(object sender,RoutedEventArgs e) { _allowReconnect = Reconnect.IsChecked == true; Edited(); }
    private void PreferenceClick(object sender,RoutedEventArgs e)
    {
        var old = _store.State.Preferences;
        var next = new AppPreferences(LightMode.IsChecked == true ? AppTheme.Light : AppTheme.Dark, RunAtLogon.IsChecked == true,
            AutoRoute.IsChecked == true, CloseTray.IsChecked == true);
        try
        {
            if (ReferenceEquals(sender,RunAtLogon) && next.RunAtLogon != old.RunAtLogon && _startup != null)
                _startup.SetRunAtLogonFromUser(next.RunAtLogon, _store.LoadStatus, () => _store.SavePreferences(next));
            else _store.SavePreferences(next);
        }
        catch (Exception ex) { Notify("Изменение не сохранено: " + ex.Message); }
        ApplyPreferences();
    }

    private void RefreshProfiles(Guid? highlighted)
    {
        ProfilePicker.ItemsSource = _store.State.Profiles;
        ProfilePicker.SelectedItem = _store.State.Profiles.FirstOrDefault(p => p.Id == highlighted) ?? _store.State.Profiles.FirstOrDefault();
        UpdateProfileSelection();
    }
    private void HighlightProfile(object sender,SelectionChangedEventArgs e) => UpdateProfileSelection();
    private void UpdateProfileSelection()
    {
        if (RenamePreset == null) return;
        var selected = ProfilePicker.SelectedItem as NamedProfile;
        ApplyPreset.IsEnabled = UpdatePreset.IsEnabled = DeletePreset.IsEnabled = RenamePreset.IsEnabled = selected != null;
        ProfileName.Text = selected?.Name ?? "";
        _confirmDelete = null; DeletePreset.Content = "Удалить";
        var active = _store.State.Profiles.FirstOrDefault(p => p.Id == _store.State.SelectedProfileId);
        ProfileNote.Text = active == null ? "Рабочий маршрут сохраняется автоматически, даже без профиля." : "Текущий профиль: " + active.Name + ". Изменения маршрута сохраняются в профиль кнопкой «Обновить маршрут».";
    }
    private void ProfileAction(Action action)
    {
        try { action(); }
        catch (Exception ex) { Notify("Профиль не изменён: " + ex.Message); }
    }
    private void CreateProfile(object sender,RoutedEventArgs e) => ProfileAction(() =>
    {
        var id = _store.CreateProfile(ProfileName.Text,CurrentRoute());
        RefreshProfiles(id); ProfileNote.Text = "Создан профиль «" + ProfileName.Text + "».";
    });
    private void RenameProfile(object sender,RoutedEventArgs e) => ProfileAction(() =>
    {
        if (ProfilePicker.SelectedItem is not NamedProfile selected) return;
        _store.RenameProfile(selected.Id,ProfileName.Text); RefreshProfiles(selected.Id);
    });
    private void UpdateProfile(object sender,RoutedEventArgs e) => ProfileAction(() =>
    {
        if (ProfilePicker.SelectedItem is not NamedProfile selected) return;
        _store.UpdateProfile(selected.Id,CurrentRoute()); RefreshProfiles(selected.Id);
        ProfileNote.Text = "Маршрут сохранён в «" + selected.Name + "».";
    });
    private void SelectPreset(object sender,RoutedEventArgs e) => ProfileAction(() =>
    {
        if (ProfilePicker.SelectedItem is not NamedProfile selected) return;
        _store.SelectProfile(selected.Id); _pendingSave = false; _saveTimer.Stop();
        LoadRoute(_store.State.LastRoute); RefreshProfiles(selected.Id); ShowPage(0);
    });
    private void DeleteProfile(object sender,RoutedEventArgs e) => ProfileAction(() =>
    {
        if (ProfilePicker.SelectedItem is not NamedProfile selected) return;
        if (_confirmDelete != selected.Id)
        {
            _confirmDelete = selected.Id; DeletePreset.Content = "Подтвердить";
            ProfileNote.Text = $"Удалить профиль «{selected.Name}»? Рабочий маршрут останется. Нажмите «Подтвердить».";
            return;
        }
        _store.DeleteProfile(selected.Id); RefreshProfiles(_store.State.SelectedProfileId);
    });
}
