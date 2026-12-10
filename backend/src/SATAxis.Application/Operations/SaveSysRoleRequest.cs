using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveSysRoleRequest(
    string Code,
    string Name,
    string Description,
    string SysMenuPermissionsJson,
    bool IsActive
)
{
    public IReadOnlyCollection<Guid>? SysUserIds { get; init; }
    public IReadOnlyCollection<Guid>? SysGroupIds { get; init; }
    public IReadOnlyCollection<string>? ResourcePermissionKeys { get; init; }
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
}
