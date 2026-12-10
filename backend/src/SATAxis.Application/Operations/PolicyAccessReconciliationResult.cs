using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record PolicyAccessReconciliationResult(
    Guid PersonId,
    string PersonName,
    string Outcome,
    string Message,
    int EvaluatedRecipients,
    int GeneratedTasks,
    int ReusedTasks,
    int MissingRecipients,
    string PhysicalCoverage,
    IReadOnlyList<PolicyAccessReconciliationTaskReference> Tasks,
    IReadOnlyList<string> Issues,
    IReadOnlyList<PolicyAccessReconciliationDeviationReference> Deviations,
    int GeneratedIdentityTasks = 0
)
{
    [JsonIgnore]
    public long? InternalOriginExecutionQueueItemId { get; init; }

    // Las tareas de una reconciliación parcial aún necesitan continuar.
    [JsonIgnore]
    public bool IsBlocked => Outcome == "NeedsAttention" && GeneratedTasks == 0 && GeneratedIdentityTasks == 0 && ReusedTasks == 0;
}
