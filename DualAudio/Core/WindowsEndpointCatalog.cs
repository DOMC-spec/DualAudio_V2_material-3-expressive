using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace DualAudio.Core;

/// <summary>Native event feed. A non-null change ID means that endpoint was removed or became inactive.</summary>
public interface IRenderEndpointFeed : IDisposable
{
    EndpointSnapshot Read();
    event Action<string?>? InventoryChanged;
}

/// <summary>All inventory reads and subscriptions run on the owner's context; native callbacks only queue work.</summary>
public sealed class WindowsEndpointCatalog : IEndpointCatalog
{
    private readonly SynchronizationContext _owner;
    private readonly IRenderEndpointFeed _feed;
    private EndpointSnapshot _last = new(null, []);
    private readonly object _pending = new();
    private HashSet<string> _losses = new(AudioRouter.IdComparer);
    private bool _queued;
    private volatile bool _disposed;
    public event EventHandler? Changed;

    public WindowsEndpointCatalog(SynchronizationContext dispatcher) : this(dispatcher, new WasapiEndpointFeed()) { }
    public WindowsEndpointCatalog(SynchronizationContext dispatcher, IRenderEndpointFeed feed)
    {
        (_owner, _feed) = (dispatcher, feed);
        _feed.InventoryChanged += OnChange;
    }

    public EndpointSnapshot Read()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            var next = _feed.Read();
            // The inventory is authoritative even if only the default endpoint lookup raced.
            if (next.Error is not null && next.DefaultId is null && _last.DefaultId is { } previous &&
                next.Active.Any(e => AudioRouter.IdComparer.Equals(e.Id, previous)))
                next = new(previous, next.Active, next.Error);
            return _last = next;
        }
        catch (COMException ex) { return new(_last.DefaultId, _last.Active, ex.Message); }
    }

    private void OnChange(string? removedId)
    {
        lock (_pending)
        {
            if (_disposed) return;
            if (removedId is not null) _losses.Add(removedId);
            if (_queued) return;
            _queued = true;
        }
        _owner.Post(_ => Deliver(), null);
    }

    private void Deliver()
    {
        HashSet<string> lost;
        lock (_pending)
        {
            if (_disposed) return;
            lost = _losses;
            _losses = new(AudioRouter.IdComparer);
            _queued = false;
        }
        // Deliver verified losses first: a final enumeration cannot distinguish a replugged
        // endpoint from the old stream. Unrelated IDs stay live, even when the next read fails.
        if (lost.Count != 0 && _last.Active.Any(e => lost.Contains(e.Id)))
        {
            _last = new(_last.DefaultId is { } id && !lost.Contains(id) ? id : null,
                _last.Active.Where(e => !lost.Contains(e.Id)));
            Changed?.Invoke(this, new KnownEndpointLoss(_last));
        }
        if (!_disposed) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _feed.InventoryChanged -= OnChange;
        _feed.Dispose();
    }
}

internal sealed class WasapiEndpointFeed : IRenderEndpointFeed
{
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    public event Action<string?>? InventoryChanged;

    public EndpointSnapshot Read()
    {
        _enumerator ??= new MMDeviceEnumerator();
        if (_notifications is null)
        {
            _notifications = _enumerator.CreateNotificationClient(useSynchronizationContext: false);
            _notifications.DeviceAdded += (_, _) => InventoryChanged?.Invoke(null);
            _notifications.DeviceRemoved += (_, e) => InventoryChanged?.Invoke(e.DeviceId);
            _notifications.DeviceStateChanged += (_, e) => InventoryChanged?.Invoke(e.NewState == DeviceState.Active ? null : e.DeviceId);
            _notifications.PropertyValueChanged += (_, _) => InventoryChanged?.Invoke(null);
            _notifications.DefaultDeviceChanged += (_, e) =>
            {
                if (e.Flow == DataFlow.Render && e.Role == Role.Multimedia) InventoryChanged?.Invoke(null);
            };
        }

        var active = new List<RenderEndpoint>();
        using var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        for (int i = 0; i < devices.Count; i++)
        {
            using var device = devices[i];
            var id = device.ID;
            string name;
            try { name = device.FriendlyName; }
            catch (COMException) { name = id; }
            active.Add(new(id, name));
        }

        string? defaultId = null;
        try
        {
            if (_enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var endpoint))
                using (endpoint) defaultId = endpoint.ID;
        }
        catch (COMException ex) { return new(null, active, ex.Message); }
        return new(defaultId, active);
    }

    public void Dispose()
    {
        try { _notifications?.Dispose(); }
        finally { _enumerator?.Dispose(); }
    }
}
