namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixImportCommitDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BatchId { get; init; }
    public Guid SecurityMatrixId { get; init; }
    public Guid SecurityMatrixVersionId { get; init; }
    public int RowsCommitted { get; init; }
    public string ChangeSummary { get; init; } = string.Empty;
}
