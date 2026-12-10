using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record GovernedUpdateReceipt(
    [property: JsonPropertyName("saved")] bool Saved,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("reconciliationTaskId")] Guid ReconciliationTaskId,
    [property: JsonPropertyName("task"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccessChangeTaskDto? Task = null);
