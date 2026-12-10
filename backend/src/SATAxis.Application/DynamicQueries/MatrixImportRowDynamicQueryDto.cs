namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixImportRowDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BatchId { get; init; }
    public int RowNumber { get; init; }
}
