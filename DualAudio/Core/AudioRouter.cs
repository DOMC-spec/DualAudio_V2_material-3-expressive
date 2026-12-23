namespace DualAudio.Core;

/// <summary>One loopback source feeding zero or more independent software copies.</summary>
public sealed partial class AudioRouter : IDisposable
{
    internal static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;
    private readonly IAudioBackend _backend;
    private readonly object _lifecycle = new();
    private Session? _session;
    private bool _disposed;

    private readonly SynchronizationContext _owner;
    internal event Action<string?, string>? RuntimeFault;

    public AudioRouter() : this(new WasapiAudioBackend(),
        new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher)) { }
    public AudioRouter(IAudioBackend backend) : this(backend, SynchronizationContext.Current ?? new SynchronizationContext()) { }
    public AudioRouter(IAudioBackend backend, SynchronizationContext owner) => (_backend, _owner) = (backend, owner);

    public RouteResult StartRouting(string? sourceId, IEnumerable<RouteTarget> targets)
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EndSession();
            if (string.IsNullOrWhiteSpace(sourceId))
                return new(false, [], "Источник недоступен.");

            var results = new List<TargetResult>();
            var seen = new HashSet<string>(IdComparer);
            try
            {
                foreach (var target in targets)
                {
                    if (string.IsNullOrWhiteSpace(target.Id)) results.Add(new(target.Id, TargetState.Invalid));
                    else if (IdComparer.Equals(sourceId, target.Id)) results.Add(new(target.Id, TargetState.ExcludedSource));
                    else if (!seen.Add(target.Id)) results.Add(new(target.Id, TargetState.Duplicate));
                    else
                    {
                        _session ??= new Session(sourceId, _backend.OpenSource(sourceId), QueueFault);
                        results.Add(_session.OpenCopy(target));
                    }
                }
                if (_session is null || _session.Copies.Count == 0)
                {
                    EndSession();
                    return new(false, results.AsReadOnly(), "Ни один дополнительный выход не запущен.");
                }
                _session.Start();
                return new(true, results.AsReadOnly());
            }
            catch (Exception ex)
            {
                EndSession();
                var stopped = results.Select(t => t.State == TargetState.Running
                    ? new TargetResult(t.Id, TargetState.Failed, "Источник не запущен.") : t).ToArray();
                return new(false, stopped, $"Не удалось запустить источник: {ex.Message}");
            }
        }
    }

    public void SetGain(string targetId, double gain)
    {
        lock (_lifecycle)
        {
            if (_session is not null && _session.Copies.TryGetValue(targetId, out var copy))
                copy.SetGain(ClampGain(gain));
        }
    }

    public void StopRouting() { lock (_lifecycle) EndSession(); }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            _disposed = true;
            EndSession();
        }
    }

    private void EndSession()
    {
        var old = _session;
        _session = null;
        old?.Dispose();
    }

    private static float ClampGain(double value) => (float)(double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1));
    private static void Release(IDisposable? resource)
    {
        try { resource?.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Audio cleanup: {0}", ex.Message); }
    }

    private sealed partial class Session(string sourceId, IAudioSource source, Action<Session, string?, IAudioCopy?, string> queueFault) : IDisposable
    {
        public string SourceId { get; } = sourceId;
        public Dictionary<string, IAudioCopy> Copies { get; } = new(IdComparer);
        // Packet callbacks never acquire the lifecycle lock. Driver disposal can join a callback.
        private readonly object _packets = new();
        private bool _accepting;

        public TargetResult OpenCopy(RouteTarget target)
        {
            IAudioCopy? copy = null;
            StreamWatch? watch = null;
            try
            {
                copy = source.OpenCopy(target.Id);
                var opened = copy;
                watch = new(copy, error => queueFault(this, target.Id, opened, error));
                copy.SetGain(ClampGain(target.Gain));
                copy.SetDelay(CompensationDelayProvider.NormalizeMilliseconds(target.DelayMilliseconds));
                copy.Play();
                lock (_packets) { Copies.Add(target.Id, copy); _watches.Add(target.Id, watch); }
                return new(target.Id, TargetState.Running);
            }
            catch (Exception ex)
            {
                watch?.Dispose();
                Release(copy);
                return new(target.Id, TargetState.Failed, ex.Message);
            }
        }

        public void Start()
        {
            _sourceWatch = new(source, error => queueFault(this, null, null, error));
            lock (_packets) _accepting = true;
            source.DataAvailable += SendPacket;
            source.Start();
        }

        private void SendPacket(ReadOnlySpan<byte> data)
        {
            lock (_packets)
            {
                if (!_accepting) return;
                foreach (var (id, copy) in Copies)
                {
                    var watch = _watches[id];
                    if (watch.Failed) continue;
                    try { copy.Write(data); }
                    catch (Exception ex) { watch.Report(ex); }
                }
            }
        }

        public void Dispose()
        {
            lock (_packets) _accepting = false;
            _sourceWatch?.Dispose();
            foreach (var watch in _watches.Values) watch.Dispose();
            _watches.Clear();
            source.DataAvailable -= SendPacket;
            Release(source);
            foreach (var copy in Copies.Values) Release(copy);
            Copies.Clear();
        }
    }
}
