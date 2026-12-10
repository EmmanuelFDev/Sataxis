using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal sealed record TechnicalRoleGraph(
    IReadOnlyCollection<TechnicalRole> Roles,
    IReadOnlyCollection<TechnicalPermission> Permissions,
    IReadOnlyCollection<TechnicalRolePermission> Links,
    IReadOnlyCollection<TechnicalRoleComposition> Relations);
