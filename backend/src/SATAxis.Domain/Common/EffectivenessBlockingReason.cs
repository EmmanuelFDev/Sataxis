namespace SATAxis.Domain.Common;

public sealed record EffectivenessBlockingReason(
    string Code,
    string Message,
    string? RelatedEntityType = null,
    Guid? RelatedEntityId = null,
    string? RelatedEntityLabel = null
);
