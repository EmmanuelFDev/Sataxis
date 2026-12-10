using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveSysUserRequest(
    string? Username,
    string? Email,
    string? DisplayName,
    [Required(ErrorMessage = "Indique el tipo de Usuario del Sistema.")] string UserType,
    bool IsActive,
    Guid? PersonId,
    string? Password = null,
    string? PasswordConfirmation = null
)
{
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
    public IReadOnlyCollection<Guid> SysGroupIds { get; init; } = [];
    public IReadOnlyCollection<Guid> SysRoleIds { get; init; } = [];
    // El DTO sólo ingresa al guardado; nunca debe mostrar la credencial al registrarse.
    public override string ToString() => nameof(SaveSysUserRequest);
}
