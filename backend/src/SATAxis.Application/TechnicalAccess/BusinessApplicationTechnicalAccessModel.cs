using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record BusinessApplicationTechnicalAccessModel(
    Guid BusinessApplicationId,
    IReadOnlyList<TechnicalRoleModelReadModel> TechnicalRoles,
    IReadOnlyList<TechnicalPermissionModelReadModel> TechnicalPermissions
);
