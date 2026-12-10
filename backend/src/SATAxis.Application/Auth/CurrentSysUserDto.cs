using System.Text.Json.Serialization;

namespace SATAxis.Application.Auth;

public sealed record CurrentSysUserDto(
    Guid SysUserPublicId,
    string Username,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    string AuthSource = "Internal",
    IReadOnlyList<string>? Groups = null
)
{
    public IReadOnlyList<string>? ResourcePermissionKeys { get; init; }
    public Guid? DirectoryAuthorizationSessionId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool CanReadWorkerMetrics => ResourcePermissionKeys is { } keys
        && keys.Contains(WorkerPermissions.ReadMetrics, StringComparer.Ordinal)
        && keys.Contains(WorkerPermissions.Read, StringComparer.Ordinal);
}
