using System.Text.Json.Serialization;
using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Operations;

public sealed record AccessRemediationObservationSummary(
    Guid ExecutionQueueItemId,
    string Status,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    [property: JsonIgnore] string ResultJson,
    [property: JsonIgnore] string ErrorMessage
)
{
    [JsonPropertyName("resultJson")]
    public string PublicResultJson => ExecutionQueuePublicSerialization.SanitizeJson(ResultJson);
    [JsonPropertyName("errorMessage")]
    public string PublicErrorMessage => ExecutionQueuePublicSerialization.SanitizeText(ErrorMessage);
}
