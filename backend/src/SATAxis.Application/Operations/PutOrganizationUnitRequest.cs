using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutOrganizationUnitRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio."), StringLength(64, ErrorMessage = "El código no puede superar los 64 caracteres.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio."), StringLength(220, ErrorMessage = "El nombre no puede superar los 220 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula."), StringLength(1000, ErrorMessage = "La descripción no puede superar los 1000 caracteres.")]
    public string Description { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El estado es obligatorio.")]
    [RegularExpression("^(Active|Inactive)$", ErrorMessage = "El estado debe ser Active o Inactive.")]
    public string Status { get; init; } = string.Empty;
    [JsonRequired] public Guid OrganizationUnitTypeId { get; init; }
    [JsonRequired] public Guid? ParentId { get; init; }
    [JsonRequired] public Guid? CompanyId { get; init; }
    [JsonRequired] public Guid? ResponsiblePersonId { get; init; }

    // En PATCH, una composición presente, incluso null, solicita reemplazarla;
    // null interno indica que la composición no se incluyó en el comando.
    [JsonRequired] public IReadOnlyList<OrganizationUnitPositionDefinition>? Positions { get; init; }
    [JsonRequired] public IReadOnlyList<OrganizationUnitPositionVersion>? PositionVersions { get; init; }

    public OrganizationTreeNodeCommand ToCommand() => new(Code, Name, Description, Status,
        OrganizationUnitTypeId, ParentId, CompanyId, ResponsiblePersonId, RowVersion.ToArray(), RequestedProperties, Positions, PositionVersions, OperationReason);
}
