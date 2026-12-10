using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleResolutionPreviewPathModel(
    IReadOnlyList<TechnicalRoleResolutionPreviewPathStepModel> Steps);
