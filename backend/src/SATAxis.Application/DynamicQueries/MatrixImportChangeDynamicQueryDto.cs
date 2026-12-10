namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixImportChangeDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BatchId { get; init; }
    public Guid SecurityMatrixId { get; init; }
    public Guid? PreviousVersionId { get; init; }
    public Guid NewVersionId { get; init; }
    public string BusinessKey { get; init; } = string.Empty;
}
