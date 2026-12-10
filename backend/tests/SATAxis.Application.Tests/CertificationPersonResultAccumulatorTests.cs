using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed class CertificationPersonResultAccumulatorTests
{
    [Fact]
    public void WeightedGroupsKeepAccessAccountAndCoverageCountsSeparate()
    {
        var accumulator=new CertificationPersonResultSemantics.Accumulator();
        accumulator.Add(new(CertificationAccessComparisonResults.Compliant,AccessKind:CertificationAccessKinds.TechnicalRole),100_000);
        accumulator.Add(new(CertificationAccessComparisonResults.Missing),2_000);
        accumulator.Add(new(CertificationAccessComparisonResults.Excess,AccessKind:CertificationAccessKinds.PlatformAccount),7);
        accumulator.Add(new(CertificationAccessComparisonResults.NotEvaluable,CertificationEvaluationReasonCodes.MissingRecipientAccount),3);
        accumulator.Add(new(CertificationAccessComparisonResults.NotApplicable),11);
        accumulator.Add(new("Resultado desconocido",AccessKind:CertificationAccessKinds.AccountDiscovery),2);
        var result=accumulator.Build();
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete,result.Status);
        Assert.Equal(102_014,result.TotalItems); Assert.Equal(102_000,result.EvaluatedCount);
        Assert.Equal(100_000,result.CompliantCount); Assert.Equal(2_000,result.FindingCount);
        Assert.Equal(7,result.AccountFindingCount); Assert.Equal(2_007,result.TotalDeviationCount);
        Assert.Equal(3,result.NotEvaluableCount); Assert.Equal(11,result.NotApplicableCount);
        Assert.False(result.EvidenceComplete); Assert.False(result.SourceEvidenceComplete);
        Assert.False(result.RecipientCoverageComplete); Assert.False(result.WithoutApplicableAccess);
        Assert.Equal(CertificationPersonEvaluationCoverageStatuses.PartiallyEvaluated,result.EvaluationCoverage);
    }

    [Theory]
    [InlineData("MissingRecipientAccount",true,false)]
    [InlineData("missingrecipientaccount",false,false)]
    [InlineData(" MissingRecipientAccount ",true,true)]
    public void GroupingPreservesTheExistingCaseAndWhitespaceRules(string reason,bool sourceComplete,bool recipientComplete)
    {
        var accumulator=new CertificationPersonResultSemantics.Accumulator();
        accumulator.Add(new(CertificationAccessComparisonResults.NotEvaluable,reason),20_000);
        var result=accumulator.Build();
        Assert.Equal(20_000,result.NotEvaluableCount); Assert.False(result.EvidenceComplete);
        Assert.Equal(sourceComplete,result.SourceEvidenceComplete);
        Assert.Equal(recipientComplete,result.RecipientCoverageComplete);
    }

    [Fact]
    public void ZeroWeightDoesNotCreateAnIncidentAndAnEmptyAccumulatorKeepsNoApplicableAccess()
    {
        var accumulator=new CertificationPersonResultSemantics.Accumulator();
        accumulator.Add(new(CertificationAccessComparisonResults.NotEvaluable,CertificationEvaluationReasonCodes.ExternalAccountAbsent),0);
        var result=accumulator.Build();
        Assert.Equal(CertificationPersonResultStatuses.NoApplicableAccess,result.Status);
        Assert.True(result.EvidenceComplete); Assert.Equal(0,result.TotalItems);
        Assert.Throws<ArgumentOutOfRangeException>(()=>accumulator.Add(new("Compliant"),-1));
    }
}
