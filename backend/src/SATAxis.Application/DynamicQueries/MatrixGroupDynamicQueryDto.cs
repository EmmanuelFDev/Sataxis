namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixGroupDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int SortOrder { get; init; }
    public IReadOnlyCollection<SecurityMatrixDynamicQueryDto>? SecurityMatrices { get; init; }
}
