using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateReportDefinitionRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(450, ErrorMessage = "El código admite hasta 450 caracteres.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(256, ErrorMessage = "El nombre admite hasta 256 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula.")]
    public string Description { get; init; } = string.Empty;
    [Required(ErrorMessage = "La categoría es obligatoria.")]
    public string Category { get; init; } = "General";
    [Required(ErrorMessage = "El formato es obligatorio.")]
    [RegularExpression("(?i:CSV|EXCEL|PDF|JSON|HTML|TXT)", ErrorMessage = "El formato del reporte no está admitido.")]
    public string DefaultFormat { get; init; } = "CSV";
    [MaxLength(128, ErrorMessage = "El campo admite hasta 128 caracteres.")] [Required(AllowEmptyStrings = true, ErrorMessage = "El tipo de consulta no puede ser nulo.")]
    public string QueryType { get; init; } = string.Empty;
    public bool IsActive { get; init; } = true;
    [MaxLength(4000)] public string? OperationReason { get; init; }

    public PutReportDefinitionRequest ToPutRequest() => new()
    {
        Code = Code, Name = Name, Description = Description, Category = Category,
        DefaultFormat = DefaultFormat, QueryType = QueryType, IsActive = IsActive,
        OperationReason = OperationReason, RowVersion = new byte[8]
    };

    public ReportDefinition ToEntity() => ToPutRequest().ToEntity();
}
