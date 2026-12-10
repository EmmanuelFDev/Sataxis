namespace SATAxis.Application.DynamicQueries;

public sealed class PersonOrganizationalAssignmentDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid PersonId { get; init; }
    public Guid OrganizationUnitPositionId { get; init; }
    public bool IsPrimary { get; init; }
    public DateTimeOffset ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string AssignmentSource { get; init; } = string.Empty;
    public Guid? SourceMatrixVersionId { get; init; }
    public Guid? ContinuationOfAssignmentId { get; init; }
    public string? ClosureReason { get; init; }
    public PersonDynamicQueryDto? Person { get; init; }
    public OrganizationUnitPositionDynamicQueryDto? OrganizationUnitPosition { get; init; }
    public IReadOnlyCollection<PersonAdditionalLaborRoleAssignmentDynamicQueryDto>? AdditionalLaborRoleAssignments { get; init; }
}
