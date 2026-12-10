using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalPlatformRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El campo Code es obligatorio.")]
    [MaxLength(450, ErrorMessage = "El código admite hasta 450 caracteres.")]
    public string Code { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "El campo Name es obligatorio.")]
    [MaxLength(180, ErrorMessage = "El nombre admite hasta 180 caracteres.")]
    public string Name { get; init; } = string.Empty;

    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo Type es obligatorio.")]
    public string Type { get; init; } = string.Empty;

    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El campo Description no puede ser nulo.")]
    public string Description { get; init; } = string.Empty;

    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo Criticality es obligatorio.")]
    public string Criticality { get; init; } = string.Empty;

    [JsonRequired]
    public Guid? TechnicalOwnerPersonId { get; init; }

    [JsonRequired]
    public Guid? FunctionalOwnerPersonId { get; init; }

    [JsonRequired]
    public Guid? SecurityOwnerPersonId { get; init; }

    [JsonRequired, Required(ErrorMessage = "El campo Environment es obligatorio.")]
    public string Environment { get; init; } = string.Empty;

    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo Status es obligatorio.")]
    [RegularExpression("Active|Inactive", ErrorMessage = "El estado debe ser Active o Inactive.")]
    public string Status { get; init; } = string.Empty;

    public SaveTechnicalPlatformRequest ToSaveRequest() => new(Code.Trim(), Name.Trim(), Type.Trim(), Description.Trim(), Criticality.Trim(), TechnicalOwnerPersonId, FunctionalOwnerPersonId, SecurityOwnerPersonId, Environment.Trim(), Status.Trim(), OperationReason);

    public static PutTechnicalPlatformRequest From(TechnicalPlatformResponse value) => new()
    {
        Code = value.Code,
        Name = value.Name,
        Type = value.Type,
        Description = value.Description,
        Criticality = value.Criticality,
        TechnicalOwnerPersonId = value.TechnicalOwnerPersonId,
        FunctionalOwnerPersonId = value.FunctionalOwnerPersonId,
        SecurityOwnerPersonId = value.SecurityOwnerPersonId,
        Environment = value.Environment,
        Status = value.Status,
        RowVersion = value.RowVersion.ToArray()
    };
}
