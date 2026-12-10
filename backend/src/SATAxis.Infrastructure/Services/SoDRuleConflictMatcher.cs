using System.Diagnostics.CodeAnalysis;
using SATAxis.Application.Access;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

/// <summary>Única interpretación de los dos lados y del alcance de una regla SoD.</summary>
internal static class SoDRuleConflictMatcher
{
    public static bool TryMatch<TAccess>(
        SoDRule rule,
        IReadOnlyDictionary<(string Kind, long Id), TAccess> accesses,
        Func<TAccess, long?> businessApplicationId,
        Func<TAccess, long?> technicalPlatformId,
        [NotNullWhen(true)] out TAccess? first,
        [NotNullWhen(true)] out TAccess? second,
        IReadOnlyDictionary<long, IReadOnlyCollection<(long ApplicationId, long PlatformId)>>? logicalRoleScopes = null)
        where TAccess : class
    {
        var (firstKey, secondKey) = ResolveSides(rule);
        if (!accesses.TryGetValue(firstKey, out first)
            || !accesses.TryGetValue(secondKey, out second))
        {
            first = null;
            second = null;
            return false;
        }

        bool InScope((string Kind, long Id) key, TAccess access)
        {
            if (!rule.TechnicalPlatformId.HasValue && !rule.BusinessApplicationId.HasValue) return true;
            if (key.Kind == TechnicalRoleResolvedKinds.TechnicalRole
                && logicalRoleScopes?.TryGetValue(key.Id, out var scopes) == true)
                return scopes.Count > 0 && scopes.All(scope =>
                    (!rule.TechnicalPlatformId.HasValue || scope.PlatformId == rule.TechnicalPlatformId)
                    && (!rule.BusinessApplicationId.HasValue || scope.ApplicationId == rule.BusinessApplicationId));
            return (!rule.TechnicalPlatformId.HasValue || technicalPlatformId(access) == rule.TechnicalPlatformId)
                && (!rule.BusinessApplicationId.HasValue || businessApplicationId(access) == rule.BusinessApplicationId);
        }
        return InScope(firstKey, first) && InScope(secondKey, second);
    }

    private static ((string Kind, long Id) First, (string Kind, long Id) Second) ResolveSides(SoDRule rule)
    {
        var first = ResolveSide(rule, true);
        var second = ResolveSide(rule, false);
        if (first == second)
            throw new InvalidOperationException($"La regla SoD {rule.Code} compara el mismo acceso en ambos lados.");
        return (first, second);
    }

    private static (string Kind, long Id) ResolveSide(SoDRule rule, bool first)
    {
        var roleId = first ? rule.FirstTechnicalRoleId : rule.SecondTechnicalRoleId;
        var permissionId = first ? rule.FirstTechnicalPermissionId : rule.SecondTechnicalPermissionId;
        if (roleId.HasValue == permissionId.HasValue)
            throw new InvalidOperationException(
                $"La regla SoD {rule.Code} debe indicar exactamente un Rol Técnico o un Permiso Técnico en cada lado.");
        return roleId.HasValue
            ? (TechnicalRoleResolvedKinds.TechnicalRole, roleId.Value)
            : (TechnicalRoleResolvedKinds.TechnicalPermission, permissionId!.Value);
    }
}
