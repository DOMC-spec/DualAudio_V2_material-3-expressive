namespace DualAudio.Core;

public enum CopyPresence { Attached, Missing, Connecting, AwaitingRetry, ExcludedSource }

public sealed record TargetChanges(IReadOnlyList<string> Add, IReadOnlyList<string> Remove,
    IReadOnlyDictionary<string, CopyPresence> States);

/// <summary>One instance per route intent. Apply Add/Remove synchronously, then report actual attachment IDs on the next call.</summary>
public sealed class TargetReconciler
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    private readonly HashSet<string> _attempted = new(Ids);
    private readonly HashSet<string> _missing = new(Ids);

    // Attempts belong to a source generation. Only verified disappearances survive a source switch.
    internal void ReleaseSource() => _attempted.Clear();

    internal void ObserveWhileSuspended(IEnumerable<string> desiredIds, IEnumerable<string> availableIds)
    {
        var desired = desiredIds.ToHashSet(Ids);
        var available = availableIds.ToHashSet(Ids);
        _attempted.IntersectWith(desired);
        _missing.IntersectWith(desired);
        foreach (var id in desired.Except(available, Ids))
        {
            _attempted.Remove(id);
            _missing.Add(id);
        }
    }

    public TargetChanges Reconcile(string sourceId, IEnumerable<string> desiredIds,
        IEnumerable<string> availableEndpointIds, IEnumerable<string> attachedIds,
        bool autoReconnect = true, string? retryId = null)
    {
        var desired = desiredIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet(Ids);
        var attached = attachedIds.ToHashSet(Ids);
        var available = availableEndpointIds.ToHashSet(Ids);
        _missing.IntersectWith(desired);
        _attempted.IntersectWith(desired);
        var states = new Dictionary<string, CopyPresence>(Ids);
        var add = new List<string>();
        foreach (var id in desired)
        {
            if (Ids.Equals(id, sourceId))
                states[id] = CopyPresence.ExcludedSource;
            else if (!available.Contains(id))
            {
                _missing.Add(id);
                _attempted.Remove(id);
                states[id] = CopyPresence.Missing;
            }
            else if (attached.Contains(id))
            {
                _missing.Remove(id);
                _attempted.Add(id);
                states[id] = CopyPresence.Attached;
            }
            else if (!Ids.Equals(id, retryId) && (_attempted.Contains(id) || (_missing.Contains(id) && !autoReconnect)))
                states[id] = CopyPresence.AwaitingRetry;
            else
            {
                _missing.Remove(id);
                _attempted.Add(id);
                states[id] = CopyPresence.Connecting;
                add.Add(id);
            }
        }
        var remove = attached.Where(id => Ids.Equals(id, sourceId) || !desired.Contains(id) || !available.Contains(id)).ToArray();
        return new(add, remove, states);
    }
}
