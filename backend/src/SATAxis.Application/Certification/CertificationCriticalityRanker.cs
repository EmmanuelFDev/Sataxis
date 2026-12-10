namespace SATAxis.Application.Certification;

public static class CertificationCriticalityRanker
{
    public static int Rank(
        string? value
    )
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "critical" => 4,
            "high" => 3,
            "medium" => 2,
            "low" => 1,
            _ => 2
        };
    }

    public static string ToSeverity(
        string criticality
    )
    {
        return Rank(criticality) switch
        {
            >= 4 => "Critical",
            3 => "High",
            2 => "Medium",
            _ => "Low"
        };
    }
}
