using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveSysGroupRequest(
    string Code,
    string Name,
    string Description,
    string GroupSource,
    string ExternalAccountName,
    bool IsActive
)
{
    public IReadOnlyCollection<Guid>? SysRoleIds { get; init; }
    public IReadOnlyCollection<Guid>? SysUserIds { get; init; }
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
}
