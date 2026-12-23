namespace DualAudio.Core;

/// <summary>Drives selected copies for one route intent. Calls are serialized by the owning route coordinator.</summary>
public sealed class LiveTargetRoute(AudioRouter router)
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
    private Dictionary<string, TargetResult> _failures = new(Ids);
    private readonly TargetReconciler _policy = new();
    private readonly Dictionary<string, RouteTarget> _attached = new(Ids);

    public void Suspend()
    {
        router.StopRouting();
        _policy.ReleaseSource();
        _failures.Clear();
        _attached.Clear();
    }

    internal void OnCopyFailed(string id, string error)
    {
        _attached.Remove(id);
        _failures[id] = new(id, TargetState.Failed, error);
    }

    public void ObserveWhileSuspended(IEnumerable<RouteTarget> selected, IEnumerable<string> availableIds) =>
        _policy.ObserveWhileSuspended(selected.Select(t => t.Id), availableIds);

    public RouteResult Update(string sourceId, IEnumerable<RouteTarget> selected, IEnumerable<string> availableIds,
        bool autoReconnect = true, string? retryId = null)
    {
        var desired = selected.Where(t => !string.IsNullOrWhiteSpace(t.Id))
            .DistinctBy(t => t.Id, Ids).ToDictionary(t => t.Id, Ids);
        var plan = _policy.Reconcile(sourceId, desired.Keys, availableIds, _attached.Keys, autoReconnect, retryId);
        var result = router.ApplyTargetDelta(sourceId, plan.Add.Select(id => desired[id]).ToArray(), plan.Remove);
        foreach (var target in result.Targets.Where(t => t.State == TargetState.Running))
        {
            if (!_attached.TryGetValue(target.Id, out var previous)) continue;
            var updated = desired[target.Id];
            if (previous.Gain != updated.Gain) router.SetGain(target.Id, updated.Gain);
            if (previous.DelayMilliseconds != updated.DelayMilliseconds) router.SetDelay(target.Id, updated.DelayMilliseconds);
        }
        _attached.Clear();
        foreach (var target in result.Targets.Where(t => t.State == TargetState.Running))
            _attached[target.Id] = desired[target.Id];
        var actual = result.Targets.ToDictionary(t => t.Id, Ids);
        var states = plan.States.Select(p => actual.TryGetValue(p.Key, out var outcome) ? outcome :
            p.Value switch {
                CopyPresence.Missing => new(p.Key, TargetState.Missing),
                CopyPresence.ExcludedSource => new(p.Key, TargetState.ExcludedSource),
                CopyPresence.AwaitingRetry when _failures.TryGetValue(p.Key, out var failed) => failed,
                CopyPresence.AwaitingRetry => new(p.Key, TargetState.AwaitingRetry),
                _ => new TargetResult(p.Key, TargetState.Failed, result.Error)
            }).ToArray();
        _failures = states.Where(t => t.State == TargetState.Failed).ToDictionary(t => t.Id, Ids);
        return new(result.IsRunning, states, result.Error);
    }
}
