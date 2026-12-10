using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public static class CertificationAccessComparisonResults
{
    public const string Compliant = "Compliant";
    public const string Missing = "Missing";
    public const string Excess = "Excess";
    public const string Forbidden = "Forbidden";
    public const string Orphan = "Orphan";
    public const string Unmapped = "Unmapped";
    public const string NotApplicable = "NotApplicable";
    public const string NotEvaluable = "NotEvaluable";
}
