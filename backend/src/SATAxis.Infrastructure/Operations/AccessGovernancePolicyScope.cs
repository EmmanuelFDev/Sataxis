using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessGovernancePolicyScope
{
    private static readonly string[][] CriticalityLabelsByRank =
    [
        [],
        ["LOW", "BAJO"],
        ["MEDIUM", "MEDIO"],
        ["HIGH", "ALTO"],
        ["CRITICAL", "CRITICO", "CRÍTICO"],
    ];

    internal static int CriticalityRank(string? criticality)
    {
        var value = criticality?.Trim().ToUpperInvariant() ?? string.Empty;
        return Math.Max(0, Array.FindIndex(CriticalityLabelsByRank, labels => labels.Contains(value)));
    }

    internal static string[] CriticalitiesAtOrAbove(string? minimum)
    {
        var rank = CriticalityRank(minimum);
        return rank == 0 ? [] : CriticalityLabelsByRank.Skip(rank).SelectMany(labels => labels).ToArray();
    }

    internal static bool IsGlobal(AccessGovernancePolicy value) => !value.TechnicalPlatformId.HasValue
        && !value.BusinessApplicationId.HasValue && value.ConnectorType.Length == 0 && !value.ConnectorId.HasValue
        && value.TechnicalAction.Length == 0 && !value.TechnicalRoleId.HasValue && !value.TechnicalPermissionId.HasValue;
}
