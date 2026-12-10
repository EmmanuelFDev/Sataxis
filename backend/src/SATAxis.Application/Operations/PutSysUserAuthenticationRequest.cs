using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Auth;

namespace SATAxis.Application.Operations;

// La ficha y el cambio de modalidad se guardan juntos; la contraseña nunca participa del PATCH genérico.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutSysUserAuthenticationRequest : PutRequest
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
    [JsonRequired, Required, MaxLength(64)]
    public string UserType { get; init; } = string.Empty;
    [JsonRequired, MaxLength(SystemPasswordPolicy.MaximumLength)]
    public string? Password { get; init; }
    [JsonRequired, MaxLength(SystemPasswordPolicy.MaximumLength)]
    public string? PasswordConfirmation { get; init; }

    [JsonRequired, Required] public IReadOnlyCollection<Guid> SysGroupIds { get; init; } = [];
    [JsonRequired, Required] public IReadOnlyCollection<Guid> SysRoleIds { get; init; } = [];
    [JsonRequired, Required, MinLength(32), MaxLength(32)] public byte[] SysGroupCollectionVersion { get; init; } = [];
    [JsonRequired, Required, MinLength(32), MaxLength(32)] public byte[] SysRoleCollectionVersion { get; init; } = [];

    public SaveSysUserRequest ToSaveRequest() =>
        new(Username, Email, DisplayName, UserType, IsActive, PersonId, Password, PasswordConfirmation) { SysGroupIds = SysGroupIds, SysRoleIds = SysRoleIds, OperationReason = OperationReason };

    public PutSysUserRequest ToProfileRequest() => new()
    {
        RowVersion = RowVersion,
        Username = Username,
        Email = Email,
        DisplayName = DisplayName,
        IsActive = IsActive,
        PersonId = PersonId, SysGroupIds = SysGroupIds, SysRoleIds = SysRoleIds,
        SysGroupCollectionVersion = SysGroupCollectionVersion, SysRoleCollectionVersion = SysRoleCollectionVersion,
        OperationReason = OperationReason
    };
}
