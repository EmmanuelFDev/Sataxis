namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueResourceReferenceDto(
    string EntityType,
    Guid EntityId,
    string DisplayName,
    string SecondaryText
);
