using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed class CertificationCampaignProgressPolicyTests
{
    [Fact]
    public void MilestonesAdvanceOnlyAfterCompletedStages()
    {
        Assert.Equal(0, CertificationCampaignProgressPolicy.NotStarted);
        Assert.Equal(2, CertificationCampaignProgressPolicy.ScopeDefinitionResolved);
        Assert.Equal(5, CertificationCampaignProgressPolicy.ScopeFrozen);
        Assert.Equal(65, CertificationCampaignProgressPolicy.AccountDiscoveryCompleted);
        Assert.Equal(85, CertificationCampaignProgressPolicy.EvidenceCaptured);
        Assert.Equal(90, CertificationCampaignProgressPolicy.EvaluationCompleted);
        Assert.Equal(98, CertificationCampaignProgressPolicy.ResultAudited);
        Assert.Equal(99, CertificationCampaignProgressPolicy.ViewPrepared);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 196)]
    [InlineData(-1, 196)]
    public void AccessCalculationDoesNotAdvanceBeforeProcessingWork(
        int processed,
        int total
    )
    {
        var percent = CertificationCampaignProgressPolicy.CalculateAccessProgress(processed, total);

        Assert.Equal(CertificationCampaignProgressPolicy.EvidenceCaptured, percent);
    }

    [Fact]
    public void AccessCalculationAdvancesOnlyWithinItsCompletedWorkRange()
    {
        var firstCompletedBatch = CertificationCampaignProgressPolicy.CalculateAccessProgress(1, 4);
        var halfCompleted = CertificationCampaignProgressPolicy.CalculateAccessProgress(2, 4);
        var fullyCompleted = CertificationCampaignProgressPolicy.CalculateAccessProgress(4, 4);

        Assert.True(firstCompletedBatch > CertificationCampaignProgressPolicy.EvidenceCaptured);
        Assert.True(halfCompleted > firstCompletedBatch);
        Assert.Equal(87, halfCompleted);
        Assert.Equal(89, fullyCompleted);
        Assert.True(fullyCompleted < CertificationCampaignProgressPolicy.EvaluationCompleted);
    }

    [Fact]
    public void AccessCalculationCannotExceedCompletedStageBoundary()
    {
        var percent = CertificationCampaignProgressPolicy.CalculateAccessProgress(10, 4);

        Assert.Equal(89, percent);
    }

    [Theory]
    [InlineData(0, 4, 5, 65)]
    [InlineData(1, 4, 20, 70)]
    [InlineData(2, 4, 35, 75)]
    [InlineData(4, 4, 64, 84)]
    [InlineData(8, 4, 64, 84)]
    [InlineData(0, 0, 5, 65)]
    public void SourceProgressUsesCompletedSourcesWithinCapturePhase(int processed, int total, int discovery, int capture)
    {
        Assert.Equal(discovery, CertificationCampaignProgressPolicy.CalculateDiscoveryProgress(processed, total));
        Assert.Equal(capture, CertificationCampaignProgressPolicy.CalculateCaptureProgress(processed, total));
    }
}
