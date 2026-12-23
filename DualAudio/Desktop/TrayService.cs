namespace DualAudio.Desktop;

public enum TrayRouteState { Stopped, Waiting, Playing }

public static class RouteActionLabels
{
    public static string ToggleLabel(this TrayRouteState state) => state switch
    {
        TrayRouteState.Stopped => "Начать",
        TrayRouteState.Waiting => "Отменить",
        TrayRouteState.Playing => "Остановить",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}

public enum TrayCommand { Open, ToggleRoute, Exit }

/// <summary>Native notification icon, owned by TrayService. UI-thread access only.</summary>
public interface ITrayIcon : IDisposable
{
    event Action<TrayCommand>? Command;
    void Update(string toggleLabel, bool canToggle, string status);
}

public sealed class TrayService : IDisposable
{
    private readonly ITrayIcon _icon;
    private readonly Action _open, _start, _stop, _exit;
    private TrayRouteState _routeState;
    private bool _canToggle, _exitRequested, _disposed;

    public static TrayService CreateWindows(Action open, Action start, Action stop, Action exit) =>
        new(new WindowsTrayIcon(), open, start, stop, exit);

    public bool ShouldHideOnClose(bool closeToTray) => closeToTray && !_exitRequested && !_disposed;

    public TrayService(ITrayIcon icon, Action open, Action start, Action stop, Action exit)
    {
        (_icon, _open, _start, _stop, _exit) = (icon, open, start, stop, exit);
        SetRouteState(TrayRouteState.Stopped, false, "Остановлен");
        _icon.Command += Handle;
    }

    public void SetRouteState(TrayRouteState state, bool canToggle, string status)
    {
        if (_disposed || _exitRequested) return;
        (_routeState, _canToggle) = (state, canToggle);
        _icon.Update(state.ToggleLabel(), canToggle, status);
    }

    private void Handle(TrayCommand command)
    {
        if (_disposed || _exitRequested) return;
        switch (command)
        {
            case TrayCommand.Open: _open(); break;
            case TrayCommand.ToggleRoute when _canToggle:
                if (_routeState == TrayRouteState.Stopped) _start(); else _stop();
                break;
            case TrayCommand.Exit:
                _exitRequested = true;
                _exit();
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Command -= Handle;
        _icon.Dispose();
    }
}
