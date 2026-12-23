using System.Security.Principal;

namespace DualAudio.Desktop;

/// <summary>A per-user desktop owner. Only a fixed activation signal is accepted, never commands or audio data.</summary>
public sealed class DesktopInstance : IDisposable
{
    private readonly Mutex _lease;
    private readonly EventWaitHandle _activate;
    private readonly RegisteredWaitHandle _listener;
    private int _disposed;

    private DesktopInstance(Mutex lease, EventWaitHandle activate, Action open)
    {
        _lease = lease;
        _activate = activate;
        _listener = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) =>
        {
            if (Volatile.Read(ref _disposed) == 0) open();
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>A secondary launcher signals the owner and returns null before it can load settings or devices.</summary>
    public static DesktopInstance? TryAcquire(string applicationName, Action open)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException("Не удалось определить пользователя Windows.");
        string name = $"{applicationName}.{sid}";
        var options = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false };
        // Open the signal first: a second shortcut can arrive before the first window has been created.
        EventWaitHandle? activate = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Open", options);
        Mutex? lease = null;
        try
        {
            lease = new Mutex(false, name + ".Owner", options, out bool first);
            if (!first)
            {
                activate.Set();
                return null;
            }
            var owner = new DesktopInstance(lease, activate, open);
            lease = null;
            activate = null;
            return owner;
        }
        finally { lease?.Dispose(); activate?.Dispose(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _listener.Unregister(null);
        _activate.Dispose();
        _lease.Dispose();
    }
}
