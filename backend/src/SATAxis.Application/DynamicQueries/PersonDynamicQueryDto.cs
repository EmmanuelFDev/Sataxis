namespace SATAxis.Application.DynamicQueries;

public sealed class PersonDynamicQueryDto : DynamicPublicEntityDto
{
    public string EmployeeNumber { get; init; } = string.Empty;
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string? DocumentNumber { get; init; }
    public string EmploymentType { get; init; } = string.Empty;
    public string EmploymentStatus { get; init; } = string.Empty;
    public DateTimeOffset? HireDate { get; init; }
    public DateTimeOffset? TerminationDate { get; init; }
    public Guid? CompanyId { get; init; }
    public Guid? CostCenterId { get; init; }
    public string Notes { get; init; } = string.Empty;
    public CompanyDynamicQueryDto? Company { get; init; }
    public CostCenterDynamicQueryDto? CostCenter { get; init; }
    public IReadOnlyCollection<PersonOrganizationalAssignmentDynamicQueryDto>? OrganizationalAssignments { get; init; }
    public IReadOnlyCollection<PersonAdditionalLaborRoleAssignmentDynamicQueryDto>? AdditionalLaborRoleAssignments { get; init; }
    public IReadOnlyCollection<SysUserDynamicQueryDto>? SysUsers { get; init; }
    public IReadOnlyCollection<AccountDynamicQueryDto>? Accounts { get; init; }
    public IReadOnlyCollection<PersonAgileRoleAssignmentDynamicQueryDto>? AgileRoleAssignments { get; init; }
}
