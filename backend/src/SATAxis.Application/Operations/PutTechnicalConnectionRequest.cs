using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalConnectionRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = "";
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = "";
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required] public string Type { get; init; } = "";
    [JsonRequired] public Guid TechnicalPlatformId { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("^(Active|Inactive)$", ErrorMessage = "El estado debe ser Active o Inactive.")] public string Status { get; init; } = "";
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(2000)] public string Description { get; init; } = "";
    [JsonRequired] public JsonElement Configuration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Credentials { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (TechnicalPlatformId == Guid.Empty) yield return new("Debe seleccionar una Plataforma Técnica.");
        foreach (var error in TechnicalConnectionUpdateConfiguration.Validate(Type, Configuration)) yield return error;
        if (Credentials is { Count: > 0 })
            foreach (var error in new ReplaceTechnicalConnectionCredentialsRequest { Values = Credentials }.Validate(context))
                yield return error;
    }
}
