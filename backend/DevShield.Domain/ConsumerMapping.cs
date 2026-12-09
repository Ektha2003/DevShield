namespace DevShield.Domain;

public sealed class ConsumerMapping : RepositoryEntity
{
    public Guid ConsumerRepositoryId { get; init; }
    public Guid CreatedBy { get; init; }
    public required string Method { get; init; }
    public required string Route { get; init; }
    public required string ConsumerPath { get; init; }
    public DateTimeOffset? RemovedAtUtc { get; set; }
}
