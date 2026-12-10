using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationCriticalityRankerTests
{
    [Theory]
    [InlineData(
        "critical",
        4)]
    [InlineData(
        " HIGH ",
        3)]
    [InlineData(
        "Medium",
        2)]
    [InlineData(
        "low",
        1)]
    [InlineData(
        "unknown",
        2)]
    [InlineData(
        null,
        2)]
    public void RankNormalizesKnownValuesAndDefaultsToMedium(
        string? value,
        int expected
    )
    {
        Assert.Equal(
            expected,
            CertificationCriticalityRanker.Rank(value));
    }

    [Theory]
    [InlineData(
        "critical",
        "Critical")]
    [InlineData(
        "high",
        "High")]
    [InlineData(
        "medium",
        "Medium")]
    [InlineData(
        "low",
        "Low")]
    [InlineData(
        "unknown",
        "Medium")]
    public void SeverityUsesTheSameCriticalityRanking(
        string criticality,
        string expected
    )
    {
        Assert.Equal(
            expected,
            CertificationCriticalityRanker.ToSeverity(criticality));
    }
}
