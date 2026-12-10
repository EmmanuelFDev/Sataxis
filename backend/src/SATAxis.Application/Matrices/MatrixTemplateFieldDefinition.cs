using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Matrices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MatrixTemplateFieldDefinition(
    [Required] string InternalName, [Required] [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")] string DisplayName,
    [Required] string FieldType, bool IsRequired, int SortOrder, string Description);
