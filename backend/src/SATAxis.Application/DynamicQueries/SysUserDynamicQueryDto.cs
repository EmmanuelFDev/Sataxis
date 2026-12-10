namespace SATAxis.Application.DynamicQueries;

public sealed class SysUserDynamicQueryDto : DynamicPublicEntityDto
{
    public string Username { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string UserType { get; init; } = string.Empty;
    public string AuthenticationSource { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public Guid? PersonId { get; init; }
    public PersonDynamicQueryDto? Person { get; init; }
    public IReadOnlyCollection<SysUserRoleDynamicQueryDto>? UserRoles { get; init; }
    public IReadOnlyCollection<SysUserGroupDynamicQueryDto>? UserGroups { get; init; }
}
