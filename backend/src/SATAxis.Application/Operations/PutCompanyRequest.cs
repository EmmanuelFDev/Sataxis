using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutCompanyRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar el código de la Empresa.")]
    public string Code { get; init; } = "";

    [JsonRequired, Required(ErrorMessage = "Debe indicar el nombre de la Empresa.")]
    [MaxLength(150, ErrorMessage = "El nombre admite hasta 150 caracteres.")]
    public string Name { get; init; } = "";

    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La razón social no puede ser nula.")]
    [MaxLength(200, ErrorMessage = "La razón social admite hasta 200 caracteres.")]
    public string LegalName { get; init; } = "";

    [JsonRequired]
    public string? TaxId { get; init; }

    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula.")]
    public string Description { get; init; } = "";

}
