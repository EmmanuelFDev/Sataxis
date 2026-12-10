namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalRoleCompositionDynamicQueryDto
{
    public Guid ReceivingTechnicalRoleId { get; init; }
    public Guid ContributingTechnicalRoleId { get; init; }
    public TechnicalRoleDynamicQueryDto? ReceivingTechnicalRole { get; init; }
    public TechnicalRoleDynamicQueryDto? ContributingTechnicalRole { get; init; }
}
