using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Api.Serialization;

namespace SATAxis.Api.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SyncSysUserGroupsRequest : IStrictJsonRequest, IValidatableObject
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar la versión de la colección.")]
    [MinLength(32, ErrorMessage = "La versión de la colección no es válida.")]
    [MaxLength(32, ErrorMessage = "La versión de la colección no es válida.")]
    public byte[] CollectionVersion { get; init; } = [];

    [JsonRequired, Required(ErrorMessage = "Debe indicar la colección de Grupos del Usuario del Sistema.")]
    public IReadOnlyList<Guid> SysGroupIds { get; init; } = [];

    [MaxLength(4000)]
    public string? OperationReason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (SysGroupIds is not null && (SysGroupIds.Contains(Guid.Empty) || SysGroupIds.Distinct().Count() != SysGroupIds.Count))
            yield return new ValidationResult("Los Grupos deben tener identificadores válidos y no repetidos.", [nameof(SysGroupIds)]);
    }
}
