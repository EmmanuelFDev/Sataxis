namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixImportWarningDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BatchId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
