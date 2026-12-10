namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalRolePermissionDynamicQueryDto
{
    public Guid TechnicalRoleId { get; init; }
    public Guid TechnicalPermissionId { get; init; }
    public TechnicalRoleDynamicQueryDto? TechnicalRole { get; init; }
    public TechnicalPermissionDynamicQueryDto? TechnicalPermission { get; init; }
}
