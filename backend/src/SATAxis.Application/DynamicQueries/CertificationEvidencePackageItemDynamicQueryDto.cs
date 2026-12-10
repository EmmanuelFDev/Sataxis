namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationEvidencePackageItemDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid CertificationEvidencePackageId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string EvidenceType { get; init; } = string.Empty;
    public string ContentHash { get; init; } = string.Empty;
}
