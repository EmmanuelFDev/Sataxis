using SATAxis.Application.Common;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SyncOrganizationUnitPositionLaborRolesRequest : PutRequest, IValidatableObject
{
    public SyncOrganizationUnitPositionLaborRolesRequest() { }
    public SyncOrganizationUnitPositionLaborRolesRequest(IReadOnlyCollection<Guid> laborRoleIds) => LaborRoleIds = laborRoleIds;

    [JsonRequired, Required]
    public IReadOnlyCollection<Guid> LaborRoleIds { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (LaborRoleIds is not null && (LaborRoleIds.Contains(Guid.Empty) || LaborRoleIds.Distinct().Count() != LaborRoleIds.Count))
            yield return new ValidationResult("Los Roles Laborales deben tener identificadores válidos y no repetidos.", [nameof(LaborRoleIds)]);
    }
}
