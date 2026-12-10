using SATAxis.Application.Common;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record SaveAgileRoleModelRequest(
    string Code,
    string Name,
    string? Description,
    [param: RegularExpression(AgileModelStatuses.ValidationPattern)] string? Status,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    string? Reason = null
)
{
    [JsonIgnore] public string? RowVersion { get; init; }
    [JsonIgnore] public IReadOnlyList<string>? RequestedProperties { get; init; }
}
