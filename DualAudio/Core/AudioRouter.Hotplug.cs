namespace DualAudio.Core;

public sealed partial class AudioRouter
{
    // Called only by LiveTargetRoute; never selects an endpoint or changes the source itself.
    internal RouteResult ApplyTargetDelta(string sourceId, IReadOnlyList<RouteTarget> additions, IReadOnlyList<string> removals)
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_session is null)
                return StartRouting(sourceId, additions);

            if (!IdComparer.Equals(sourceId, _session.SourceId))
                throw new InvalidOperationException("Сначала остановите захват прежнего источника.");

            foreach (var id in removals) _session.CloseCopy(id);
            var results = _session.Copies.Keys.Select(id => new TargetResult(id, TargetState.Running)).ToList();
            foreach (var target in additions)
                results.Add(_session.OpenCopy(target));
            if (_session.Copies.Count != 0) return new(true, results);
            EndSession();
            return new(false, results, "Ни один дополнительный выход не запущен.");
        }
    }

    private sealed partial class Session
    {
        public void CloseCopy(string id)
        {
            IAudioCopy? copy;
            lock (_packets)
            {
                if (!Copies.Remove(id, out copy)) return;
                _watches[id].Dispose();
                _watches.Remove(id);
            }
            // Driver cleanup may wait for a callback. Don't hold the packet lock here.
            Release(copy);
        }
    }
}
