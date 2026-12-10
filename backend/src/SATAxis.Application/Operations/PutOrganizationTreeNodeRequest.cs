using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutOrganizationTreeNodeRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio."), StringLength(64, ErrorMessage = "El código no puede superar los 64 caracteres.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio."), StringLength(220, ErrorMessage = "El nombre no puede superar los 220 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula."), StringLength(1000, ErrorMessage = "La descripción no puede superar los 1000 caracteres.")]
    public string Description { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El estado es obligatorio.")]
    public string Status { get; init; } = string.Empty;
    [JsonRequired] public Guid OrganizationUnitTypeId { get; init; }
    [JsonRequired] public Guid? ParentId { get; init; }
    [JsonRequired] public Guid? CompanyId { get; init; }
    [JsonRequired] public Guid? ResponsiblePersonId { get; init; }
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired, Required(ErrorMessage = "El tipo de nodo es obligatorio.")]
    public string Type { get; init; } = string.Empty;

    public OrganizationNodeCommand ToNodeCommand() => new()
    {
        Id = Id, Type = Type, Code = Code, Name = Name, Description = Description, Status = Status,
        OrganizationUnitTypeId = OrganizationUnitTypeId, ParentId = ParentId, CompanyId = CompanyId,
        ResponsiblePersonId = ResponsiblePersonId, RowVersion = RowVersion.ToArray(),
        OperationReason = OperationReason
    };
}
