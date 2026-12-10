using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleResolutionPreviewTargetModel(
    string TargetKind,
    Guid? TargetId,
    string Code,
    string Name,
    string ExecutionMode,
    string EffectiveSource,
    IReadOnlyList<TechnicalRoleResolutionPreviewPathModel> Sources,
    TechnicalAccessDestination Destination
);
