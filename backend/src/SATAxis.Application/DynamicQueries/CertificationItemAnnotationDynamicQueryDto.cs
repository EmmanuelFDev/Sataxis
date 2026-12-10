namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationItemAnnotationDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid CertificationItemId { get; init; }
    public int AnnotationNumber { get; init; }
    public string Comment { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long FileSize { get; init; }
    public string ContentHash { get; init; } = string.Empty;
}
