using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPersonResultProjectorTests
{
    [Fact]
    public void ErrorBelongsOnlyToThePersonWithAnUnresolvedAccess()
    {
        var people = new[]
        {
            Person(1, "Ana"),
            Person(2, "Bruno")
        };
        var outcomes = new Dictionary<long, CertificationPersonAccessOutcome[]>
        {
            [1] =
            [
                new(CertificationAccessComparisonResults.Missing),
                new(CertificationAccessComparisonResults.NotEvaluable,
                    CertificationEvaluationReasonCodes.MissingSourceEvidence)
            ],
            [2] = [new(CertificationAccessComparisonResults.Compliant)]
        };

        var results = CertificationPersonResultProjector.Project(people, outcomes, null, true)
            .ToDictionary(result => result.Person.PersonId);

        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, results[1].Metrics.Status);
        Assert.Equal(1, results[1].Metrics.FindingCount);
        Assert.Equal(1, results[1].Metrics.NotEvaluableCount);
        Assert.Equal(CertificationPersonResultStatuses.CertifiedWithoutFindings, results[2].Metrics.Status);
    }

    private static CertificationPersonContextSnapshot Person(long id, string name) => new(
        id, Guid.NewGuid(), 1, name, $"LEG-{id}", DateTimeOffset.Parse("2026-09-30T12:00:00Z"),
        [], [], []);
}
