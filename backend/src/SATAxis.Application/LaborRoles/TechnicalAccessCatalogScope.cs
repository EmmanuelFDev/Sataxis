namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessCatalogScope(
    Guid? TechnicalPlatformId,
    string? ConnectorType,
    string? MinimumCriticality,
    bool MatchDeclaredRoleScope = false
);
