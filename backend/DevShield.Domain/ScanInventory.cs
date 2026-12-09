namespace DevShield.Domain;

public sealed class RepositoryScanFile : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public required string Path { get; init; }
    public required string Kind { get; init; }
    public required string BlobSha { get; init; }
    public int ByteCount { get; init; }
}

public sealed class RepositoryScanEndpoint : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public required string Path { get; init; }
    public required string Method { get; init; }
    public required string Route { get; init; }
    public required string EvidenceKind { get; init; }
}
