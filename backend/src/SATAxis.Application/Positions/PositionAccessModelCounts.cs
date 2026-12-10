namespace SATAxis.Application.Positions;

public sealed record PositionAccessModelCounts(
    int Roles,
    int DirectPermissions,
    int InheritedPermissions
)
{
    public int TotalPermissions => DirectPermissions + InheritedPermissions;
}
