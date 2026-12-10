namespace SATAxis.Infrastructure;

/// <summary>Alcance derivado; no se persiste ni se configura por separado.</summary>
internal sealed class ApplicationPlatformScope
{
    public long BusinessApplicationId { get; init; }
    public long TechnicalPlatformId { get; init; }
}
