using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionIdentifierGeneratorTests
{
    [Fact]
    public void ParallelOperationalIdentifiersRemainUniqueAndBounded()
    {
        const int sampleSize = 2_000;
        var connectorRuns = Enumerable.Range(0, sampleSize)
            .AsParallel()
            .Select(_ => ExecutionIdentifierGenerator.CreateConnectorRunNumber())
            .ToArray();
        var certificationRuns = Enumerable.Range(0, sampleSize)
            .AsParallel()
            .Select(_ => ExecutionIdentifierGenerator.CreateCertificationRunNumber())
            .ToArray();
        var deviations = Enumerable.Range(0, sampleSize)
            .AsParallel()
            .Select(_ => ExecutionIdentifierGenerator.CreateCertificationDeviationNumber())
            .ToArray();

        Assert.Equal(connectorRuns.Length, connectorRuns.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(certificationRuns.Length, certificationRuns.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(deviations.Length, deviations.Distinct(StringComparer.Ordinal).Count());
        Assert.All(connectorRuns, value => Assert.Matches("^CONN-[0-9]{17}-[0-9a-f]{32}$", value));
        Assert.All(certificationRuns, value => Assert.Matches("^CERT-[0-9]{17}-[0-9a-f]{32}$", value));
        Assert.All(deviations, value => Assert.Matches("^CERT-DEV-[0-9]{17}-[0-9a-f]{32}$", value));
        Assert.All(connectorRuns.Concat(certificationRuns).Concat(deviations), value => Assert.True(value.Length <= 64));
    }
}
