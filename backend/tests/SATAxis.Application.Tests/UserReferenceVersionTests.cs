using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class UserReferenceVersionTests
{
    [Fact]
    public void LoginActivityDoesNotInvalidateMembershipButSecurityDoes()
    {
        var user = new SysUser { Username = "operator", IsActive = true };
        byte[] Membership() => UserReferenceVersion.Collection("SysRoleUsers", 9, [user], []);
        var members = Membership();
        var own = UserReferenceVersion.Capture(user, true);
        user.LastLoginAt = DateTimeOffset.UtcNow;
        user.LastDirectorySyncAt = DateTimeOffset.UtcNow;
        Assert.Equal(members, Membership());
        Assert.Equal(own, UserReferenceVersion.Capture(user, true));
        user.PasswordHash = "changed";
        Assert.NotEqual(own, UserReferenceVersion.Capture(user, true));
        Assert.Equal(members, Membership());
        user.IsActive = false;
        Assert.NotEqual(members, Membership());
        user.IsActive = true;
        user.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(1);
        Assert.NotEqual(members, Membership());
    }

    [Fact]
    public void CollectionIncludesItsOwnerAndLinks()
    {
        var a = UserReferenceVersion.Collection("SysGroupUsers", 1, [], []);
        Assert.NotEqual(a, UserReferenceVersion.Collection("SysRoleUsers", 1, [], []));
        Assert.NotEqual(a, UserReferenceVersion.Collection("SysGroupUsers", 2, [], []));
        Assert.NotEqual(a, UserReferenceVersion.Collection("SysGroupUsers", 1, [], [new SysUserGroup()]));
    }
}
