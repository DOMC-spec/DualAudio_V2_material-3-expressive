using System.Collections.Immutable;

namespace DualAudio.Core;

public sealed record RenderEndpoint(string Id, string Name);

/// <summary>Active render endpoints only, copied from Windows. No live COM objects escape.</summary>
public sealed class EndpointSnapshot(string? defaultId, IEnumerable<RenderEndpoint> active, string? error = null)
{
    public string? Error { get; } = error;
    public string? DefaultId { get; } = defaultId;
    public ImmutableArray<RenderEndpoint> Active { get; } = [.. active];

    public RenderEndpoint? ResolveSource(string? pinnedId) =>
        Active.FirstOrDefault(e => StringComparer.OrdinalIgnoreCase.Equals(e.Id, pinnedId ?? DefaultId));

    public IEnumerable<RenderEndpoint> CopyCandidates(string? pinnedId) =>
        ResolveSource(pinnedId) is { } source
            ? Active.Where(e => !StringComparer.OrdinalIgnoreCase.Equals(e.Id, source.Id)) : [];
}
