using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SoDLogicalRoleScopeTests
{
    [Fact]
    public void ScopedRuleUsesEveryDerivedDestinationWithoutRequiringAnOwnerOnTheContainer()
    {
        var rule = new SoDRule { FirstTechnicalRoleId = 1, SecondTechnicalPermissionId = 2,
            BusinessApplicationId = 10, TechnicalPlatformId = 20 };
        var accesses = new Dictionary<(string, long), Access>
        {
            [(TechnicalRoleResolvedKinds.TechnicalRole, 1)] = new(null, null),
            [(TechnicalRoleResolvedKinds.TechnicalPermission, 2)] = new(10, 20)
        };
        var scopes = new Dictionary<long, IReadOnlyCollection<(long, long)>> { [1] = [(10, 20)] };
        Assert.True(SoDRuleConflictMatcher.TryMatch(rule, accesses, access => access.ApplicationId,
            access => access.PlatformId, out _, out _, scopes));
        scopes[1] = [(10, 20), (11, 20)];
        Assert.False(SoDRuleConflictMatcher.TryMatch(rule, accesses, access => access.ApplicationId,
            access => access.PlatformId, out _, out _, scopes));
        scopes[1] = [];
        Assert.False(SoDRuleConflictMatcher.TryMatch(rule, accesses, access => access.ApplicationId,
            access => access.PlatformId, out _, out _, scopes));
        rule.BusinessApplicationId = null;
        rule.TechnicalPlatformId = null;
        Assert.True(SoDRuleConflictMatcher.TryMatch(rule, accesses, access => access.ApplicationId,
            access => access.PlatformId, out _, out _, scopes));
    }

    private sealed record Access(long? ApplicationId, long? PlatformId);
}
