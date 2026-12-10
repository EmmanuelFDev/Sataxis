namespace SATAxis.Application.Positions;

public sealed record PositionAccessModelReadModel(
    IReadOnlyDictionary<string, object?> Position,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> RoleRequirements,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> DirectPermissions,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> InheritedPermissions,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> TechnicalRolePermissions,
    PositionAccessModelCounts Counts
);
