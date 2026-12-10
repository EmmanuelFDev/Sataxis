namespace SATAxis.Application.DynamicQueries;

public sealed class ReportDefinitionDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string DefaultFormat { get; init; } = string.Empty;
    public string QueryType { get; init; } = string.Empty;
    public bool IsActive { get; init; }
}
