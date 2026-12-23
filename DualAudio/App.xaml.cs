using System.IO;
using System.Windows;
using DualAudio.Desktop;

namespace DualAudio;

public partial class App : Application
{
    private DesktopInstance? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            _instance = DesktopInstance.TryAcquire("DualAudio.Desktop", () =>
            {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                    Dispatcher.BeginInvoke(() => (MainWindow as DualAudio.MainWindow)?.OpenWindow());
            });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException or InvalidOperationException)
        {
            MessageBox.Show("Не удалось проверить, запущен ли DualAudio. Звук не включён.\n" + ex.Message,
                "DualAudio", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }
        if (_instance == null) { Shutdown(); return; }
        base.OnStartup(e);
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { base.OnExit(e); }
        finally { _instance?.Dispose(); }
    }
}
