namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalConnectionParameterDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid TechnicalConnectionId { get; init; }
    public string Key { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsSensitive { get; init; }
    public string ValueType { get; init; } = string.Empty;
}
