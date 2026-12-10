using SATAxis.Domain.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>Identifica los períodos de un movimiento aplicado y conserva su programación original.</summary>
public sealed class PersonOrganizationalMovement : PublicEntity
{
    public long PersonId { get; set; }
    public long SourceAssignmentId { get; set; }
    public long TargetAssignmentId { get; set; }
    public long? ReturnAssignmentId { get; set; }
    public long PreparationQueueItemId { get; set; }
    public DateTimeOffset RequestedStartAt { get; set; }
    public DateTimeOffset? RequestedReturnAt { get; set; }
    public DateTimeOffset? OriginalValidTo { get; set; }
    public string? OriginalClosureReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public DateTimeOffset? CompensatedAt { get; set; }
    public string Reason { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonOrganizationalAssignment? SourceAssignment { get; private set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonOrganizationalAssignment? TargetAssignment { get; private set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonOrganizationalAssignment? ReturnAssignment { get; private set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExecutionQueueItem? PreparationQueueItem { get; private set; }
}
