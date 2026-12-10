using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutConnectorRequest : PutRequest, IValidatableObject
{
    [UpdateRequestMetadata] public bool ReviewExistingRecipients { get; set; }
    [UpdateRequestMetadata, MaxLength(256)] public string? RecipientRetentionGeneralVersion { get; set; }
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = "";
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = "";
    [JsonRequired] public Guid TechnicalConnectionId { get; init; }
    [JsonRequired] public Guid? TechnicalOwnerPersonId { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("^(Active|Inactive)$", ErrorMessage = "El estado debe ser Active o Inactive.")] public string Status { get; init; } = "";
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(2000)] public string Description { get; init; } = "";
    [JsonRequired] public bool ReadOnlyMode { get; init; }
    [JsonRequired] public bool SupportsRemediation { get; init; }
    [JsonRequired, Required] public PutConnectorConfigurationRequest Configuration { get; init; } = null!;

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (TechnicalConnectionId == Guid.Empty) yield return new("Debe seleccionar una Conexión Técnica.");
        if (Configuration is not null)
        {
            var errors = new List<ValidationResult>();
            Validator.TryValidateObject(Configuration, new ValidationContext(Configuration), errors, true);
            foreach (var error in errors) yield return error;
        }
    }
}
