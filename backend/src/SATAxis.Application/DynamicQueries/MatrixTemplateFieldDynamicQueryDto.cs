namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixTemplateFieldDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid MatrixTemplateId { get; init; }
    public string InternalName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string FieldType { get; init; } = string.Empty;
    public bool IsRequired { get; init; }
    public int SortOrder { get; init; }
    public string Description { get; init; } = string.Empty;
    public MatrixTemplateDynamicQueryDto? MatrixTemplate { get; init; }
}
