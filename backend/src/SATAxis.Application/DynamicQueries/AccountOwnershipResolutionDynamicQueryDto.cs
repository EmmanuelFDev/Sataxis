namespace SATAxis.Application.DynamicQueries;

public sealed class AccountOwnershipResolutionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid AccountDiscoveryObservationId { get; init; }
    public Guid PersonId { get; init; }
    public Guid DecidedBySysUserId { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string DependencyRevision { get; init; } = string.Empty;
    public DateTimeOffset DecidedAt { get; init; }
}
