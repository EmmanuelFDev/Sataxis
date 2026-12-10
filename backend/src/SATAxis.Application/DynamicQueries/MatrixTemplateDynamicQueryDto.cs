namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixTemplateDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string MatrixType { get; init; } = string.Empty;
    public Guid? BusinessApplicationId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public TechnicalPlatformDynamicQueryDto? TechnicalPlatform { get; init; }
    public IReadOnlyCollection<MatrixTemplateFieldDynamicQueryDto>? Fields { get; init; }
}
