using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExecutionQueueTaskKind { ModelChange, AccessRemediation }

public sealed record ExecutionQueueTaskReferenceDto(Guid Id, ExecutionQueueTaskKind Kind, bool IsOrigin);
