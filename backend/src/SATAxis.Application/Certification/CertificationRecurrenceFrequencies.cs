using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public static class CertificationRecurrenceFrequencies
{
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public const string Monthly = "Monthly";
    public const string Annual = "Annual";

    public static readonly IReadOnlyList<string> All = [Daily, Weekly, Monthly, Annual];
}
