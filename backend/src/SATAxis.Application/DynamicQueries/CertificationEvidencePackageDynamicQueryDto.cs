namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationEvidencePackageDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid CertificationCampaignRunId { get; init; }
    public string PackageNumber { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset GeneratedAt { get; init; }
    public string IntegrityHash { get; init; } = string.Empty;
}
