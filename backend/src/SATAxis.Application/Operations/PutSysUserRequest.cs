using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutSysUserRequest : PutRequest
{
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(256)]
    public string Username { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(320)]
    public string Email { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(256)]
    public string DisplayName { get; init; } = string.Empty;
    [JsonRequired]
    public bool IsActive { get; init; }
    [JsonRequired]
    public Guid? PersonId { get; init; }

    [JsonRequired, Required] public IReadOnlyCollection<Guid> SysGroupIds { get; init; } = [];
    [JsonRequired, Required] public IReadOnlyCollection<Guid> SysRoleIds { get; init; } = [];
    [JsonRequired, Required, MinLength(32), MaxLength(32)] public byte[] SysGroupCollectionVersion { get; init; } = [];
    [JsonRequired, Required, MinLength(32), MaxLength(32)] public byte[] SysRoleCollectionVersion { get; init; } = [];

    public SaveSysUserRequest ToSaveRequest(string userType) =>
        new(Username, Email, DisplayName, userType, IsActive, PersonId) { SysGroupIds = SysGroupIds, SysRoleIds = SysRoleIds, OperationReason = OperationReason };

    public static PutSysUserRequest From(SysUserResponse value) => new()
    {
        RowVersion = value.RowVersion.ToArray(), Username = value.Username, Email = value.Email,
        DisplayName = value.DisplayName, IsActive = value.IsActive, PersonId = value.PersonId,
        SysGroupIds = value.SysGroupIds, SysRoleIds = value.SysRoleIds,
        SysGroupCollectionVersion = value.SysGroupCollectionVersion, SysRoleCollectionVersion = value.SysRoleCollectionVersion
    };
}
