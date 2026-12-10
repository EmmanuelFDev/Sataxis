namespace SATAxis.Application.DynamicQueries;

public sealed class PersonAdditionalLaborRoleAssignmentDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid PersonId { get; init; }
    public Guid LaborRoleId { get; init; }
    public Guid? PersonOrganizationalAssignmentId { get; init; }
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string AssignmentSource { get; init; } = string.Empty;
    public Guid? SourceMatrixVersionId { get; init; }
    public string AssignmentReason { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public PersonDynamicQueryDto? Person { get; init; }
    public LaborRoleDynamicQueryDto? LaborRole { get; init; }
    public PersonOrganizationalAssignmentDynamicQueryDto? PersonOrganizationalAssignment { get; init; }
}
