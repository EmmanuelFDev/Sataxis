namespace SATAxis.Application.TechnicalAccess;

public sealed record EffectiveAccessCalculation(
    long PersonId,
    DateTimeOffset EffectiveAt,
    bool PersonIsActive,
    IReadOnlyList<EffectiveTechnicalAccess> Roles,
    IReadOnlyList<EffectiveTechnicalAccess> Permissions
)
{
    public int ExpectedCount => Roles.Count(x => x.Expected) + Permissions.Count(x => x.Expected);
    public int ObservedCount => Roles.Count(x => x.Observed) + Permissions.Count(x => x.Observed);
    public int OkCount => Roles.Count(x => x.Classification == EffectiveAccessClassifications.Ok)
        + Permissions.Count(x => x.Classification == EffectiveAccessClassifications.Ok);
    public int MissingCount => Roles.Count(x => x.Classification == EffectiveAccessClassifications.Missing)
        + Permissions.Count(x => x.Classification == EffectiveAccessClassifications.Missing);
    public int ExcessCount => Roles.Count(x => x.Classification == EffectiveAccessClassifications.Excess)
        + Permissions.Count(x => x.Classification == EffectiveAccessClassifications.Excess);
}
