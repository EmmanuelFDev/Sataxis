using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public static class CertificationRecurrenceDayModes
{
    public const string DayOfMonth = "DayOfMonth";
    public const string Relative = "Relative";

    public static readonly IReadOnlyList<string> All = [DayOfMonth, Relative];
}
