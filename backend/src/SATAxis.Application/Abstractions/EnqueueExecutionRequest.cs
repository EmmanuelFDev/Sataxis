using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

public sealed record EnqueueExecutionRequest(
    string JobType,
    string QueueName = "default",
    string PayloadJson = "{}",
    string Priority = "Normal",
    int PriorityWeight = 100,
    DateTimeOffset? AvailableAt = null,
    string RequestSource = "UI",
    string EntityType = "",
    [property: JsonIgnore] long? InternalEntityId = null,
    int MaxAttempts = 3,
    [property: JsonIgnore] long? InternalParentExecutionQueueItemId = null,
    string OperationType = "",
    IReadOnlyList<EnqueueExecutionResourceRequest>? Resources = null,
    [property: JsonIgnore] Guid? ExplicitPublicId = null
);
