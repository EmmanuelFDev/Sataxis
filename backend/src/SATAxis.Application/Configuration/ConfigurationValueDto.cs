using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record ConfigurationValueDto(
    string Key,
    string Value,
    bool HasValue,
    string ValueType,
    bool IsSensitive,
    string Description,
    string Group,
    bool IsEditable
)
{
    public string? RequiredWritePermission { get; init; }
}
