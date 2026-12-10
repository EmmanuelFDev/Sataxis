using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleResolutionPreviewCapabilityModel(
    Guid TechnicalPermissionId,
    string Code,
    string Name,
    IReadOnlyList<TechnicalRoleResolutionPreviewPathModel> Sources
);
