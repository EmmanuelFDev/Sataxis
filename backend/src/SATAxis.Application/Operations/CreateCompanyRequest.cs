using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateCompanyRequest
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar el código de la Empresa.")]
    public string Code { get; init; } = "";
    [JsonRequired, Required(ErrorMessage = "Debe indicar el nombre de la Empresa.")]
    [MaxLength(150, ErrorMessage = "El nombre admite hasta 150 caracteres.")]
    public string Name { get; init; } = "";
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La razón social no puede ser nula.")]
    [MaxLength(200, ErrorMessage = "La razón social admite hasta 200 caracteres.")]
    public string LegalName { get; init; } = "";
    [JsonRequired] public string? TaxId { get; init; }
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula.")]
    public string Description { get; init; } = "";
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }

    public PutCompanyRequest ToDefinition() => new()
    {
        Code = Code, Name = Name, LegalName = LegalName, TaxId = TaxId,
        Description = Description, OperationReason = OperationReason, RowVersion = new byte[8]
    };
}
