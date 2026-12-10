using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed class CertificationPersonResultSemanticsTests
{
    [Fact]
    public void ExcessPlatformAccountIsAFindingWithoutInventingATechnicalAccess()
    {
        var result = CertificationPersonResultSemantics.Consolidate([
            new CertificationPersonAccessOutcome(CertificationAccessComparisonResults.Excess,
                AccessKind: CertificationAccessKinds.PlatformAccount)]);

        Assert.Equal(CertificationPersonResultStatuses.WithFindings, result.Status);
        Assert.Equal(0, result.TotalItems);
        Assert.Equal(0, result.FindingCount);
        Assert.Equal(1, result.AccountFindingCount);
        Assert.Equal(1, result.TotalDeviationCount);
        Assert.False(result.WithoutApplicableAccess);
        Assert.True(result.EvidenceComplete);
    }

    [Fact]
    public void CoverageIncidentCreatesErrorWithoutInventingAnAccessOrClaimingNoApplicableAccess()
    {
        var result = CertificationPersonResultSemantics.Consolidate([
            new CertificationPersonAccessOutcome(" notevaluable ", CertificationEvaluationReasonCodes.MissingSourceEvidence,
                CertificationAccessKinds.EvidenceCoverage)]);
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, result.Status);
        Assert.Equal(0, result.TotalItems);
        Assert.Equal(0, result.NotEvaluableCount);
        Assert.False(result.WithoutApplicableAccess);
        Assert.False(result.EvidenceComplete);
    }

    [Fact]
    public void NoItemsAreReportedAsNoApplicableAccessInsteadOfCertified()
    {
        var result = CertificationPersonResultSemantics.Consolidate(Array.Empty<string>());

        Assert.Equal(CertificationPersonResultStatuses.NoApplicableAccess, result.Status);
        Assert.Equal(CertificationPersonEvaluationCoverageStatuses.NoApplicableAccess, result.EvaluationCoverage);
        Assert.True(result.EvidenceComplete);
        Assert.True(result.WithoutApplicableAccess);
    }

    [Fact]
    public void ExplicitNotApplicableItemIsCountedSeparately()
    {
        var result = CertificationPersonResultSemantics.Consolidate(
            new[] { CertificationAccessComparisonResults.NotApplicable });

        Assert.Equal(CertificationPersonResultStatuses.NoApplicableAccess, result.Status);
        Assert.Equal(0, result.EvaluatedCount);
        Assert.Equal(0, result.NotEvaluableCount);
        Assert.Equal(1, result.NotApplicableCount);
        Assert.True(result.WithoutApplicableAccess);
    }

    [Fact]
    public void MissingRecipientMakesCoverageIncompleteWithoutBlamingTheSource()
    {
        var result = CertificationPersonResultSemantics.Consolidate(
        [
            new CertificationPersonAccessOutcome(
                CertificationAccessComparisonResults.NotEvaluable,
                CertificationEvaluationReasonCodes.MissingRecipientAccount)
        ]);

        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, result.Status);
        Assert.Equal(CertificationPersonEvaluationCoverageStatuses.NotEvaluable, result.EvaluationCoverage);
        Assert.False(result.EvidenceComplete);
        Assert.True(result.SourceEvidenceComplete);
        Assert.False(result.RecipientCoverageComplete);
    }

    [Fact]
    public void ConfirmedAccessAndMissingRecipientProducePartialEvaluation()
    {
        var result = CertificationPersonResultSemantics.Consolidate(
        [
            new CertificationPersonAccessOutcome(CertificationAccessComparisonResults.Compliant),
            new CertificationPersonAccessOutcome(
                CertificationAccessComparisonResults.NotEvaluable,
                CertificationEvaluationReasonCodes.MissingRecipientAccount)
        ]);

        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, result.Status);
        Assert.Equal(CertificationPersonEvaluationCoverageStatuses.PartiallyEvaluated, result.EvaluationCoverage);
        Assert.Equal(1, result.EvaluatedCount);
    }

    [Fact]
    public void UnknownComparisonIsInconclusiveInsteadOfFinding()
    {
        var result = CertificationPersonResultSemantics.Consolidate(new[] { string.Empty });

        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, result.Status);
        Assert.Equal(0, result.FindingCount);
        Assert.Equal(1, result.NotEvaluableCount);
        Assert.False(result.SourceEvidenceComplete);
    }

    [Theory]
    [MemberData(nameof(OutcomeMatrix))]
    public void ConsolidatesFortyCoverageAndFindingCombinations(
        int compliantCount,
        bool hasFinding,
        bool hasNotApplicable,
        string inconclusiveReason
    )
    {
        var outcomes = Enumerable.Repeat(
                new CertificationPersonAccessOutcome(CertificationAccessComparisonResults.Compliant),
                compliantCount)
            .ToList();
        if (hasFinding)
        {
            outcomes.Add(new CertificationPersonAccessOutcome(CertificationAccessComparisonResults.Missing));
        }
        if (hasNotApplicable)
        {
            outcomes.Add(new CertificationPersonAccessOutcome(CertificationAccessComparisonResults.NotApplicable));
        }
        if (inconclusiveReason.Length > 0)
        {
            outcomes.Add(new CertificationPersonAccessOutcome(
                CertificationAccessComparisonResults.NotEvaluable,
                inconclusiveReason));
        }

        var result = CertificationPersonResultSemantics.Consolidate(outcomes);
        var hasInconclusive = inconclusiveReason.Length > 0;
        var evaluatedCount = compliantCount + (hasFinding ? 1 : 0);
        var expectedStatus = hasInconclusive
            ? CertificationPersonResultStatuses.CoverageIncomplete
            : hasFinding
                ? CertificationPersonResultStatuses.WithFindings
                : evaluatedCount == 0
                    ? CertificationPersonResultStatuses.NoApplicableAccess
                    : CertificationPersonResultStatuses.CertifiedWithoutFindings;

        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(evaluatedCount, result.EvaluatedCount);
        Assert.Equal(hasFinding ? 1 : 0, result.FindingCount);
        Assert.Equal(hasNotApplicable ? 1 : 0, result.NotApplicableCount);
        Assert.Equal(hasInconclusive ? 1 : 0, result.NotEvaluableCount);
        Assert.Equal(!hasInconclusive, result.EvidenceComplete);
        Assert.Equal(!IsRecipientReason(inconclusiveReason), result.RecipientCoverageComplete);
        Assert.Equal(!hasInconclusive || IsRecipientReason(inconclusiveReason), result.SourceEvidenceComplete);
    }

    public static IEnumerable<object[]> OutcomeMatrix()
    {
        var reasons = new[]
        {
            string.Empty,
            CertificationEvaluationReasonCodes.MissingSourceEvidence,
            CertificationEvaluationReasonCodes.MissingRecipientAccount,
            CertificationEvaluationReasonCodes.AmbiguousRecipientAccount,
            CertificationEvaluationReasonCodes.MissingApplicationConnector
        };

        foreach (var compliantCount in new[] { 0, 1 })
        foreach (var hasFinding in new[] { false, true })
        foreach (var hasNotApplicable in new[] { false, true })
        foreach (var reason in reasons)
        {
            yield return new object[] { compliantCount, hasFinding, hasNotApplicable, reason };
        }
    }

    private static bool IsRecipientReason(
        string reason
    )
    {
        return reason is CertificationEvaluationReasonCodes.MissingRecipientAccount
            or CertificationEvaluationReasonCodes.AmbiguousRecipientAccount
            or CertificationEvaluationReasonCodes.MissingApplicationConnector;
    }
}
