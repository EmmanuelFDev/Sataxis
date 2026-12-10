using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public static class CertificationRecurrenceWeekOrdinals
{
    public const string First = "First";
    public const string Second = "Second";
    public const string Third = "Third";
    public const string Fourth = "Fourth";
    public const string Last = "Last";

    public static readonly IReadOnlyList<string> All = [First, Second, Third, Fourth, Last];
}
