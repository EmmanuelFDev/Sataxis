using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Perfil completo y cambios técnicos de una edición conjunta de Aplicación.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutBusinessApplicationDefinitionRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)]
    public string Code { get; init; } = "";
    [JsonRequired, Required, MaxLength(180)]
    public string Name { get; init; } = "";
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = "";
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required]
    public string Criticality { get; init; } = "";
    [JsonRequired]
    public Guid? FunctionalOwnerPersonId { get; init; }
    [JsonRequired]
    public Guid? TechnicalOwnerPersonId { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression(BusinessApplicationConfiguredStatuses.ValidationPattern)]
    public string Status { get; init; } = "";
    [JsonRequired, Required]
    public string CertificationFrequency { get; init; } = "";
    [JsonRequired, Required]
    public Guid[] BusinessProcessIds { get; init; } = [];
    [JsonRequired]
    public IReadOnlyList<Guid>? ConnectorIds { get; init; }
    [JsonRequired, Required]
    public IReadOnlyList<ApplicationPermissionDraftChange> Permissions { get; init; } = [];
    [JsonRequired, Required]
    public IReadOnlyList<ApplicationRoleDraftChange> Roles { get; init; } = [];
    [JsonRequired]
    public IReadOnlyList<Guid>? OriginalConnectorIds { get; init; }

    [JsonRequired]
    public IReadOnlyList<ApplicationConnectorConfigurationChange>? ConnectorConfigurations { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (BusinessProcessIds is not null && (BusinessProcessIds.Contains(Guid.Empty)
            || BusinessProcessIds.Distinct().Count() != BusinessProcessIds.Length))
            yield return new ValidationResult("Los Procesos deben tener identificadores válidos y no repetidos.", [nameof(BusinessProcessIds)]);
    }

    public SaveBusinessApplicationDefinitionRequest ToSaveDefinitionRequest() => new(
        new(Code, Name, Description, Criticality, FunctionalOwnerPersonId, TechnicalOwnerPersonId,
            Status, CertificationFrequency, BusinessProcessIds, ConnectorIds), Convert.ToBase64String(RowVersion),
        Permissions, Roles, OperationReason, OriginalConnectorIds, ConnectorConfigurations);
}
