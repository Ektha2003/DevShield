using DevShield.Domain;

namespace DevShield.Application.Scanning;

public sealed class ScanLimits
{
    public int MaxRepositoryKiB { get; init; } = 250_000;
    public int MaxFileBytes { get; init; } = 512 * 1024;
    public int MaxFiles { get; init; } = 1_000;
    public int MaxTotalBytes { get; init; } = 20 * 1024 * 1024;
    public int MaxTreeRequests { get; init; } = 100;
    public int MaxSeconds { get; init; } = 120;
    public int MaxNodes { get; init; } = 10_000;
    public int MaxEdges { get; init; } = 30_000;
    public string[] ExcludedDirectories { get; init; } = [];
}

public sealed record PinnedRepository(long Id, string Owner, string Name, string Branch, string CommitSha,
    string TreeSha, long SizeKiB)
{
    public string FullName => $"{Owner}/{Name}";
}

public sealed record ScanSourceFile(string Path, string BlobSha, int Size, string Kind, string? Text);
public sealed record FileInventory(int Discovered, int Eligible, int Excluded, int Unsupported);
public sealed record ScanIssue(string Reason, string Path, int? Line);
public sealed record FileCoverage(FileInventory Inventory, int? Analysed, int Failed, int Unread, ScanIssue[] Issues);
public sealed record SourceSnapshot(IReadOnlyList<ScanSourceFile> Files, IReadOnlyList<string> Limitations,
    FileInventory? Inventory = null);

public interface IRepositoryScanSource
{
    Task<PinnedRepository> PinAsync(long installation, long repository, CancellationToken cancellationToken);
    Task<SourceSnapshot> ReadAsync(long installation, PinnedRepository pin, ScanLimits limits,
        CancellationToken cancellationToken);
}

public sealed record ScanSummary(Guid Id, string CommitSha, string? DefaultBranch, ScanStatus Status,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? StartedAtUtc, DateTimeOffset? FinishedAtUtc, int Progress,
    string? CoverageJson);

public interface IScanProgressPublisher
{
    Task PublishAsync(Guid userId, Guid workspaceId, Guid repositoryId, Guid scanId, int progress,
        ScanStatus status, CancellationToken cancellationToken);
}

public sealed record ScanFileSummary(Guid Id, string Path, string Kind, int ByteCount, string BlobSha);
public sealed record ScanSymbolSummary(Guid Id, string Path, string Kind, string? Name, int Line, string? EvidenceKind);
public sealed record ScanEndpointSummary(Guid Id, string Path, string Route, string Method, string EvidenceKind);
public sealed record ScanGraphNode(Guid Id, string Kind, string? Label, string? Path);
public sealed record ScanGraphEdge(Guid SourceId, Guid TargetId, string Kind, string? EvidenceKind);
public sealed record ScanGraph(Guid? ScanId, IReadOnlyList<ScanGraphNode> Nodes, IReadOnlyList<ScanGraphEdge> Edges,
    bool Truncated);
