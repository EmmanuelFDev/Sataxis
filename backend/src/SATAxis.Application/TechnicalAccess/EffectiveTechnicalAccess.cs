namespace SATAxis.Application.TechnicalAccess;

public sealed record EffectiveTechnicalAccess(
    string AccessType,
    long AccessId,
    Guid Id,
    string Code,
    string Name,
    long? TechnicalPlatformId,
    string TechnicalPlatformName,
    long? BusinessApplicationId,
    string? ApplicationName,
    bool Expected,
    bool Observed,
    string Classification,
    IReadOnlyList<EffectiveAccessOrigin> ExpectedOrigins,
    IReadOnlyList<EffectiveAccessOrigin> ObservedOrigins
)
{
    public string? ConfiguredStatus { get; init; }
    public string? MaterializationMode { get; init; }
    public IReadOnlyList<EffectivePhysicalTarget> PhysicalTargets { get; init; } = [];

    public bool TryResolveExpectedExpiresAt(
        long accountId,
        out DateTimeOffset? expiresAt
    )
    {
        var applicableOrigins = ExpectedOrigins
            .Where(x => !x.AccountId.HasValue || x.AccountId == accountId)
            .ToArray();
        if (applicableOrigins.Length == 0)
        {
            expiresAt = null;
            return false;
        }

        expiresAt = applicableOrigins.Any(x => !x.ValidTo.HasValue)
            ? null
            : applicableOrigins.Max(x => x.ValidTo!.Value);
        return true;
    }
}
