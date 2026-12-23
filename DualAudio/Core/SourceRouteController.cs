namespace DualAudio.Core;

/// <summary>Source selection and explicit run intent are separate from whether any copy is actually playing.
/// All public commands and catalog notifications run on the same serialized (normally UI) context.</summary>
public sealed class SourceRouteController : IDisposable
{
    private readonly IEndpointCatalog _catalog;
    private readonly AudioRouter _router;
    private RouteTarget[] _targets = [];
    private bool _autoReconnect = true;
    private LiveTargetRoute? _live;
    private bool _disposed;
    private string? _sourceFault;
    public SourceSelection Sources { get; }
    public bool RunRequested => _live is not null;
    public bool WaitingForSource => RunRequested && Sources.Source is null;
    public RouteResult Result { get; private set; } = new(false, []);
    public event EventHandler? Changed;

    public SourceRouteController(IEndpointCatalog catalog, AudioRouter router)
    {
        _catalog = catalog;
        _router = router;
        Sources = new(catalog);
        Sources.Changed += OnSourceChanged;
        _router.RuntimeFault += OnRuntimeFault;
    }

    public void SetTargets(IEnumerable<RouteTarget> targets, bool autoReconnect = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var next = targets.ToArray();
        if (next.SequenceEqual(_targets) && _autoReconnect == autoReconnect) return;
        _targets = next;
        _autoReconnect = autoReconnect;
        Apply();
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (RunRequested) return;
        _sourceFault = null;
        _live = new(_router);
        Apply();
    }

    public void Stop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _live?.Suspend();
        _live = null;
        Result = new(false, []);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Retry(string targetId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (RunRequested && Sources.Source is not null)
        {
            _sourceFault = null;
            Apply(targetId);
        }
    }

    private void OnSourceChanged(object? sender, SourceSelectionChanged e)
    {
        if (e.SourceChanged)
        {
            _sourceFault = null;
            _live?.Suspend();
        }
        Apply();
    }

    private void OnRuntimeFault(string? targetId, string error)
    {
        if (_disposed || _live is null) return;
        if (targetId is null)
        {
            _live.Suspend();
            _sourceFault = error;
        }
        else _live.OnCopyFailed(targetId, error);
        Apply();
    }

    private void Apply(string? retryId = null)
    {
        var available = Sources.Snapshot.Active.Select(e => e.Id);
        if (_live is null) Result = new(false, []);
        else if (_sourceFault is not null)
        {
            _live.ObserveWhileSuspended(_targets, available);
            Result = new(false, _targets.DistinctBy(t => t.Id, AudioRouter.IdComparer)
                .Select(t => new TargetResult(t.Id, TargetState.Failed, _sourceFault)).ToArray(), _sourceFault);
        }
        else if (Sources.Source is { } source)
            Result = _live.Update(source.Id, _targets, available, _autoReconnect, retryId);
        else
        {
            _live.ObserveWhileSuspended(_targets, available);
            var reason = Sources.PinnedId is null
                ? "Нет устройства вывода Windows по умолчанию."
                : "Закреплённый источник недоступен. Ожидание подключения.";
            Result = new(false, [], Sources.Snapshot.Error is { } error ? $"{reason} {error}" : reason);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _live = null;
        Result = new(false, []);
        _router.RuntimeFault -= OnRuntimeFault;
        Sources.Changed -= OnSourceChanged;
        Sources.Dispose();
        try { _router.Dispose(); }
        finally { _catalog.Dispose(); }
    }
}
