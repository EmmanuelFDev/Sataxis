using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileDashboardCounters(
    int ActiveTribes,
    int ActiveSquads,
    int AssignedPeople,
    int DerivedPermissions,
    int UnexpectedPermissions,
    int SoDConflicts
);
