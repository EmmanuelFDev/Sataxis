using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueItemLogDto(
    [property: JsonIgnore] long InternalId,
    Guid? ExecutionQueueItemId,
    DateTimeOffset Timestamp,
    string Level,
    [property: JsonIgnore] string Message,
    [property: JsonIgnore] string DetailsJson,
    string QueueName,
    string JobType,
    string Status,
    string LockedByWorkerName,
    string CorrelationId
)
{
    [JsonPropertyName("message")]
    public string PublicMessage => ExecutionQueuePublicSerialization.SanitizeText(Message);

    [JsonPropertyName("detailsJson")]
    public string PublicDetailsJson => ExecutionQueuePublicSerialization.SanitizeJson(DetailsJson);
}
