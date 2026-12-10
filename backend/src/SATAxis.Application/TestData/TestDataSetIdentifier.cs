using System.Text;

namespace SATAxis.Application.TestData;

public static class TestDataSetIdentifier
{
    public const string Default = "default";

    public static string Normalize(string? identifier)
        => string.IsNullOrWhiteSpace(identifier)
            ? Default : identifier.Normalize(NormalizationForm.FormC).Trim();

    public static bool Equals(string? left, string? right)
        => string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
}
