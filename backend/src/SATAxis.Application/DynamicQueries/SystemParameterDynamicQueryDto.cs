namespace SATAxis.Application.DynamicQueries;

public sealed class SystemParameterDynamicQueryDto : DynamicRelatedEntityDto
{
    public string Key { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Group { get; init; } = string.Empty;
    public string ValueType { get; init; } = string.Empty;
    public bool IsSensitive { get; init; }
    public bool IsEditable { get; init; }
}
