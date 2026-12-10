using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Agile;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAgileStructureRoleConfigurationRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, RegularExpression("^(Tribe|Squad|Chapter|Guild)$")]
    public string StructureType { get; init; } = string.Empty;

    [JsonRequired]
    public Guid StructureId { get; init; }

    [JsonRequired]
    public Guid AgileRoleId { get; init; }

    [JsonRequired]
    [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidFrom { get; init; }

    [JsonRequired]
    [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidTo { get; init; }

    [JsonRequired, Required, MaxLength(500)]
    public IReadOnlyList<Guid> TechnicalRoleIds { get; init; } = [];

    [JsonRequired, Required, MaxLength(1000)]
    public IReadOnlyList<Guid> TechnicalPermissionIds { get; init; } = [];

    [JsonRequired, Required, RegularExpression(AgileStructureRoleConfigurationStatuses.ValidationPattern,
        ErrorMessage = "El estado debe ser Activo o Inactivo.")]
    public string Status { get; init; } = string.Empty;


    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StructureId == Guid.Empty || AgileRoleId == Guid.Empty)
            yield return new ValidationResult(
                "La estructura y el Rol Agile deben usar identificadores públicos válidos.",
                [nameof(StructureId), nameof(AgileRoleId)]);

        if (ValidFrom >= ValidTo)
            yield return new ValidationResult(
                "La fecha y hora hasta deben ser posteriores a la fecha y hora desde.",
                [nameof(ValidTo)]);

        if (TechnicalRoleIds.Contains(Guid.Empty) || TechnicalRoleIds.Distinct().Count() != TechnicalRoleIds.Count)
            yield return new ValidationResult(
                "Los Roles Técnicos deben ser válidos y no repetidos.",
                [nameof(TechnicalRoleIds)]);

        if (TechnicalPermissionIds.Contains(Guid.Empty)
            || TechnicalPermissionIds.Distinct().Count() != TechnicalPermissionIds.Count)
            yield return new ValidationResult(
                "Los Permisos Técnicos deben ser válidos y no repetidos.",
                [nameof(TechnicalPermissionIds)]);
    }

    public static PutAgileStructureRoleConfigurationRequest From(AgileStructureRoleConfigurationItem item) => new()
    {
        RowVersion = Convert.FromBase64String(item.RowVersion),
        StructureType = item.StructureType,
        StructureId = item.StructureId,
        AgileRoleId = item.AgileRoleId,
        ValidFrom = item.ValidFrom,
        ValidTo = item.ValidTo,
        Status = item.Status,
        TechnicalRoleIds = item.TechnicalRoleIds,
        TechnicalPermissionIds = item.TechnicalPermissionIds
    };

    public SaveAgileStructureRoleConfigurationRequest ToSaveRequest() =>
        new(
            StructureType,
            StructureId,
            AgileRoleId,
            ValidFrom,
            ValidTo,
            TechnicalRoleIds,
            TechnicalPermissionIds,
            OperationReason)
        {
            Status = Status,
            RowVersion = Convert.ToBase64String(RowVersion)
        };
}
