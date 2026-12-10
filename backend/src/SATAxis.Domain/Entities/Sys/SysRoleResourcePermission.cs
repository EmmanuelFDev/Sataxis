namespace SATAxis.Domain.Entities;

public sealed class SysRoleResourcePermission
{
    public long SysRoleId { get; set; }
    public SysRole Role { get; set; } = null!;
    public string PermissionKey { get; set; } = string.Empty;
    public DateTimeOffset GrantedAt { get; set; }
    public long? GrantedBySysUserId { get; set; }
}
