using SATAxis.Application.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileTransverseOverview(
    IReadOnlyList<AgileTransverseNode> Nodes,
    int Page,
    int PageSize,
    int Total,
    int ActiveStructures,
    int AssignedPeople,
    int StructureRoleConfigurationCount,
    int PendingChanges,
    int UnexpectedPermissions,
    int SoDConflicts
);
