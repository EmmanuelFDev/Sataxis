namespace SATAxis.Application.TechnicalAccess;

public sealed record EffectiveAccessOrigin(
    string SourceType,
    long SourceId,
    string SourceName,
    string Reason,
    long? PersonOrganizationalAssignmentId = null,
    long? OrganizationUnitId = null,
    long? OrganizationUnitPositionId = null,
    long? PositionId = null,
    long? LaborRoleId = null,
    long? LaborRoleCompositionId = null,
    long? PersonAdditionalLaborRoleAssignmentId = null,
    long? PersonAgileRoleAssignmentId = null,
    long? AgileStructureRoleConfigurationId = null,
    long? AgileRoleId = null,
    string? StructureType = null,
    long? StructureId = null,
    string? StructureName = null,
    long? AccessPolicyExceptionId = null,
    long? CertificationItemId = null,
    long? AccessDeviationId = null,
    long? AgileTechnicalCompositionId = null,
    long? ParentTechnicalRoleId = null,
    long? TechnicalCompositionId = null,
    long? AccountId = null,
    string? AccountName = null,
    DateTimeOffset? ValidTo = null
)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<long>? ExcludedRoles { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<long>? ExcludedPermissions { get; init; }
}
