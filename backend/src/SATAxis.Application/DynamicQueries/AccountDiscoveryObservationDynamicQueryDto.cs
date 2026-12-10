namespace SATAxis.Application.DynamicQueries;

public sealed class AccountDiscoveryObservationDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid AccountDiscoveryExecutionId { get; init; }
    public string ExternalAccountId { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    public string DependencyRevision { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public Guid? PersonId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? AccountIdentityRevision { get; init; }
    public Guid? AccountOwnershipResolutionId { get; init; }
}
