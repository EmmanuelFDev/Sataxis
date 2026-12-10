namespace SATAxis.Application.Abstractions;

public sealed record GovernedOperationRealtimeChangeDto
{
    private GovernedOperationRealtimeChangeDto(
        Guid? operationId,
        string entityType,
        Guid? entityId,
        string changeKind)
    {
        OperationId = operationId;
        EntityType = entityType;
        EntityId = entityId;
        ChangeKind = changeKind;
    }

    public Guid? OperationId { get; }
    public string EntityType { get; }
    public Guid? EntityId { get; }
    public string ChangeKind { get; }

    public static GovernedOperationRealtimeChangeDto OperationalState(
        Guid operationId,
        string entityType,
        Guid? entityId = null) => ForOperation(
            operationId,
            entityType,
            GovernedOperationRealtimeChangeKinds.OperationalState,
            entityId);

    public static GovernedOperationRealtimeChangeDto RowChanged(
        Guid operationId,
        string entityType,
        Guid? entityId = null) => ForOperation(
            operationId,
            entityType,
            GovernedOperationRealtimeChangeKinds.RowChanged,
            entityId);

    public static GovernedOperationRealtimeChangeDto RowChanged(
        string entityType,
        Guid entityId) => ForEntity(
            entityType,
            entityId,
            GovernedOperationRealtimeChangeKinds.RowChanged);

    public static GovernedOperationRealtimeChangeDto ListComposition(
        Guid operationId,
        string entityType,
        Guid? entityId = null) => ForOperation(
            operationId,
            entityType,
            GovernedOperationRealtimeChangeKinds.ListComposition,
            entityId);

    public static GovernedOperationRealtimeChangeDto ListComposition(
        string entityType,
        Guid? entityId = null) => new(
            null,
            RequiredEntityType(entityType),
            entityId,
            GovernedOperationRealtimeChangeKinds.ListComposition);

    public GovernedOperationRealtimeChangeDto WithoutOperationReference() =>
        new(null, EntityType, EntityId, ChangeKind);

    private static GovernedOperationRealtimeChangeDto ForOperation(
        Guid operationId,
        string entityType,
        string changeKind,
        Guid? entityId)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("La operación en tiempo real no puede estar vacía.", nameof(operationId));
        if (entityId == Guid.Empty)
            throw new ArgumentException("La entidad en tiempo real no puede estar vacía.", nameof(entityId));
        return new(operationId, RequiredEntityType(entityType), entityId, changeKind);
    }

    private static GovernedOperationRealtimeChangeDto ForEntity(
        string entityType,
        Guid entityId,
        string changeKind)
    {
        if (entityId == Guid.Empty)
            throw new ArgumentException("La entidad en tiempo real no puede estar vacía.", nameof(entityId));
        return new(null, RequiredEntityType(entityType), entityId, changeKind);
    }

    private static string RequiredEntityType(string entityType) =>
        GovernedRealtimeEntityTypes.NormalizeRequired(entityType);
}

public sealed record GovernedOperationsDeltaDto(
    long Cursor,
    IReadOnlyList<GovernedOperationRealtimeChangeDto> Changes
)
{
    public Guid StreamId { get; init; }
}

public static class GovernedOperationRealtimeChangeKinds
{
    public const string OperationalState = "OperationalState";
    public const string RowChanged = "RowChanged";
    public const string ListComposition = "ListComposition";
}
