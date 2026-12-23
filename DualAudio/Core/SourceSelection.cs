namespace DualAudio.Core;

/// <summary>Adapter raises notifications on the owner's serialized context; the owner disposes it.</summary>
public interface IEndpointCatalog : IDisposable
{
    EndpointSnapshot Read();
    event EventHandler? Changed;
}

internal sealed class KnownEndpointLoss(EndpointSnapshot snapshot) : EventArgs
{
    public EndpointSnapshot Snapshot { get; } = snapshot;
}

public sealed class SourceSelectionChanged(bool sourceChanged) : EventArgs
{
    public bool SourceChanged { get; } = sourceChanged;
}

/// <summary>Tracks the source identity separately from target list and friendly-name changes.</summary>
public sealed class SourceSelection : IDisposable
{
    private readonly IEndpointCatalog _catalog;
    public string? PinnedId { get; private set; }
    public EndpointSnapshot Snapshot { get; private set; }
    public RenderEndpoint? Source => Snapshot.ResolveSource(PinnedId);
    public event EventHandler<SourceSelectionChanged>? Changed;

    public SourceSelection(IEndpointCatalog catalog, string? pinnedId = null)
    {
        _catalog = catalog;
        PinnedId = pinnedId;
        Snapshot = catalog.Read();
        _catalog.Changed += OnCatalogChanged;
    }

    /// <summary>A null preference follows Windows; an absent non-null ID waits for that device.</summary>
    public void Select(string? pinnedId)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(pinnedId, PinnedId)) return;
        var before = Source?.Id;
        PinnedId = pinnedId;
        Notify(before);
    }

    private void OnCatalogChanged(object? sender, EventArgs e) =>
        Publish(e is KnownEndpointLoss loss ? loss.Snapshot : _catalog.Read());

    public void Refresh() => Publish(_catalog.Read());

    private void Publish(EndpointSnapshot snapshot)
    {
        var before = Source?.Id;
        Snapshot = snapshot;
        Notify(before);
    }

    private void Notify(string? before) =>
        Changed?.Invoke(this, new(!StringComparer.OrdinalIgnoreCase.Equals(before, Source?.Id)));

    public void Dispose() => _catalog.Changed -= OnCatalogChanged;
}
