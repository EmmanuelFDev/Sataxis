using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

/// <summary>Configuración operativa editable del Conector, sin transporte ni credenciales.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutConnectorConfigurationRequest : IValidatableObject
{
    // Ausente conserva la personalización actual; [] vuelve al contrato nativo.
    [MaxLength(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PutConnectorOperationRequest[]? NativeOperations { get; init; }
    [JsonRequired, Required, RegularExpression("Production|QA")] public string Mode { get; init; } = "Production";
    [Required(AllowEmptyStrings = true, ErrorMessage = "El código de aplicación no puede ser nulo."), MaxLength(128, ErrorMessage = "El código de aplicación no puede superar 128 caracteres.")]
    public string ApplicationCode { get; init; } = "";
    [MaxLength(4000), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? BaseDn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? UserFilter { get; init; }
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(32000)] public string AccessQuery { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(32000)] public string ScopedAccessQuery { get; init; } = "";
    public IReadOnlyList<ConnectorAccessMechanismConfiguration> Mechanisms { get; init; } = [];
    [Required, RegularExpression("Native|SqlTable|Custom", ErrorMessage = "El origen de cuentas no es válido.")]
    public string AccountSource { get; init; } = "Native";
    [Required(ErrorMessage = "Indique un tipo de identificador externo válido."),
     MaxLength(128, ErrorMessage = "El tipo de identificador externo no puede superar 128 caracteres.")]
    public string ExternalAccountIdType { get; init; } = "ExternalId";
    [Required, RegularExpression("^(Global|Custom|Disabled)$", ErrorMessage = "El modo de política de nombres no es válido.")]
    public string AccountNamePolicyMode { get; init; } = "Global";
    [JsonRequired, Required, RegularExpression("^(Inherit|Retire|Keep)$", ErrorMessage = "Seleccione una regla válida para los vínculos de Cuentas receptoras.")]
    public string RecipientRetentionMode { get; init; } = AccountRecipientRetentionPolicy.Inherit;
    [Required(AllowEmptyStrings = true), MaxLength(8192)] public string AccountNamePolicyExpression { get; init; } = "";
    public bool AccountNamePolicyCaseSensitive { get; init; }
    [Required(AllowEmptyStrings = true), MaxLength(32000)] public string AccountEnumerationQuery { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(32000)] public string LookupByExternalIdCommandTemplate { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(32000)] public string LookupByNameCommandTemplate { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(128)] public string AccountTableSchema { get; init; } = "dbo";
    [Required(AllowEmptyStrings = true), MaxLength(128)] public string AccountTable { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(128)] public string AccountIdColumn { get; init; } = "Id";
    [Required(AllowEmptyStrings = true), MaxLength(128)] public string AccountNameColumn { get; init; } = "UserName";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (NativeOperations is null) yield break;
        var request = new PutConnectorOperationsRequest { Operations = NativeOperations };
        foreach (var error in request.Validate(new ValidationContext(request))) yield return error;
    }
}
