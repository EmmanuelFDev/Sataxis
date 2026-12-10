using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleResolutionPreviewPathStepModel(
    Guid? TechnicalRoleId,
    string Code,
    string Name,
    string? RelationKindToNext
);
