using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationAccessDeviationBuilderTests
{
    [Theory]
    [InlineData(CertificationAccessComparisonResults.Compliant, CertificationAccessKinds.TechnicalPermission)]
    [InlineData(CertificationAccessComparisonResults.NotEvaluable, CertificationAccessKinds.TechnicalPermission)]
    [InlineData(CertificationAccessComparisonResults.NotApplicable, CertificationAccessKinds.TechnicalPermission)]
    [InlineData(CertificationAccessComparisonResults.Compliant, CertificationAccessKinds.PlatformAccount)]
    [InlineData(CertificationAccessComparisonResults.NotEvaluable, CertificationAccessKinds.PlatformAccount)]
    [InlineData(CertificationAccessComparisonResults.NotApplicable, CertificationAccessKinds.PlatformAccount)]
    [InlineData(CertificationAccessComparisonResults.Compliant, CertificationAccessKinds.AccountDiscovery)]
    [InlineData(CertificationAccessComparisonResults.NotEvaluable, CertificationAccessKinds.AccountDiscovery)]
    [InlineData(CertificationAccessComparisonResults.NotApplicable, CertificationAccessKinds.AccountDiscovery)]
    public void NonFindingResultsDoNotCreateAccessRemediationDeviations(
        string comparisonResult,
        string accessKind
    )
    {
        var evaluation = new CertificationEvaluation(
            "candidate",
            1,
            null,
            2,
            3,
            accessKind,
            4,
            "PERM",
            "Permiso",
            comparisonResult,
            comparisonResult != CertificationAccessComparisonResults.NotApplicable,
            false,
            "Medium",
            string.Empty,
            string.Empty,
            Array.Empty<CertificationAccessSource>(),
            Array.Empty<CertificationObservedSource>());

        var deviations = CertificationAccessDeviationBuilder.Build(
            10,
            20,
            [evaluation],
            [new CertificationItem { Id = 30 }]);

        Assert.Empty(deviations);
    }
}
