using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Positions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutPositionRequest : PutRequest
{
    [JsonRequired, Required, MaxLength(64)]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(180)]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required, RegularExpression("Low|Medium|High|Critical", ErrorMessage = "La criticidad no es válida.")]
    public string Criticality { get; init; } = "Medium";
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("Active|Inactive", ErrorMessage = "El estado no es válido.")]
    public string Status { get; init; } = "Active";
    [JsonRequired]
    public Guid? ResponsiblePersonId { get; init; }

    public static PutPositionRequest From(PositionLaborRoleModelReadModel model) => new()
    {
        ResponsiblePersonId = model.ResponsiblePersonId,
        Code = model.Code, Name = model.Name, Description = model.Description,
        Criticality = model.Criticality, Status = model.Status, RowVersion = Convert.FromBase64String(model.RowVersion)
    };

    public SavePositionLaborRoleModelRequest ToSaveRequest(IReadOnlyList<Guid> laborRoleIds) =>
        new(Code, Name, Description, Criticality, Status, laborRoleIds, Convert.ToBase64String(RowVersion), OperationReason ?? "Modificación de Posición Laboral")
        { ResponsiblePersonId = ResponsiblePersonId, RequestedProperties = RequestedProperties ?? ["code", "name", "description", "criticality", "status", "responsiblePersonId"] };
}
