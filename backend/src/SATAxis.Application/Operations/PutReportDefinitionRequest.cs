using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutReportDefinitionRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(450, ErrorMessage = "El código admite hasta 450 caracteres.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(256, ErrorMessage = "El nombre admite hasta 256 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula.")]
    public string Description { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "La categoría es obligatoria.")]
    public string Category { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El formato es obligatorio.")]
    [RegularExpression("(?i:CSV|EXCEL|PDF|JSON|HTML|TXT)", ErrorMessage = "El formato del reporte no está admitido.")]
    public string DefaultFormat { get; init; } = string.Empty;
    [MaxLength(128, ErrorMessage = "El campo admite hasta 128 caracteres.")] [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El tipo de consulta no puede ser nulo.")]
    public string QueryType { get; init; } = string.Empty;
    [JsonRequired]
    public bool IsActive { get; init; }

    public ReportDefinition ToEntity() => new()
    {
        Code = Code.Trim(), Name = Name.Trim(), Description = Description.Trim(), Category = Category.Trim(),
        DefaultFormat = DefaultFormat.Trim().ToUpperInvariant(), QueryType = QueryType.Trim(), IsActive = IsActive
    };

    public static PutReportDefinitionRequest From(ReportDefinition value) => new()
    {
        Code = value.Code, Name = value.Name, Description = value.Description, Category = value.Category,
        DefaultFormat = value.DefaultFormat, QueryType = value.QueryType, IsActive = value.IsActive,
        RowVersion = value.RowVersion.ToArray()
    };

    public static PutReportDefinitionRequest From(ReportDefinitionResponse value) => new()
    {
        Code = value.Code, Name = value.Name, Description = value.Description, Category = value.Category,
        DefaultFormat = value.DefaultFormat, QueryType = value.QueryType, IsActive = value.IsActive,
        RowVersion = value.RowVersion.ToArray()
    };
}
