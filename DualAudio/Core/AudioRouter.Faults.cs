namespace DualAudio.Core;

public sealed partial class AudioRouter
{
    // A native callback can run inside Play/Write or be joined by Dispose. Only enqueue here.
    private void QueueFault(Session session, string? id, IAudioCopy? copy, string error) =>
        _owner.Post(_ =>
        {
            lock (_lifecycle)
            {
                if (!ReferenceEquals(_session, session)) return;
                if (id is null) EndSession();
                else
                {
                    if (!session.Copies.TryGetValue(id, out var current) || !ReferenceEquals(current, copy)) return;
                    session.CloseCopy(id);
                    if (session.Copies.Count == 0) EndSession();
                }
            }
            RuntimeFault?.Invoke(id, error);
        }, null);

    private sealed partial class Session
    {
        private StreamWatch? _sourceWatch;
        private readonly Dictionary<string, StreamWatch> _watches = new(IdComparer);
    }

    private sealed class StreamWatch : IDisposable
    {
        private readonly IAudioStreamLifetime? _stream;
        private readonly Action<string> _report;
        private int _ended;
        public bool Failed => Volatile.Read(ref _ended) != 0;
        public StreamWatch(object stream, Action<string> report)
        {
            _stream = stream as IAudioStreamLifetime;
            _report = report;
            if (_stream is not null) _stream.Stopped += Report;
        }
        public void Report(Exception? error)
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0)
                _report(error?.Message ?? "Аудиопоток неожиданно остановлен.");
        }
        public void Dispose()
        {
            Interlocked.Exchange(ref _ended, 1);
            if (_stream is not null) _stream.Stopped -= Report;
        }
    }
}
