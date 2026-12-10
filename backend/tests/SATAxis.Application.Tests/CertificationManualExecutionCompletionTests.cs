using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationManualExecutionCompletionTests
{
    [Theory]
    [InlineData("Scheduled", "Active")]
    [InlineData("Paused", "Paused")]
    [InlineData("Cancelled", "Cancelled")]
    [InlineData("Completed", "Completed")]
    public void AdditionalRunPublishesItsResultWithoutChangingTheAgenda(string status, string recurrenceStatus)
    {
        var start = DateTimeOffset.UtcNow.AddDays(3);
        var end = start.AddDays(30);
        var campaign = new CertificationCampaign { Status = status, RecurrenceStatus = recurrenceStatus,
            StartDate = start, EndDate = end, NextOccurrenceAt = start, RecurrenceRevision = 4,
            RecurrenceGeneratedOccurrences = 2, RecurrenceMaxOccurrences = 7, Schedule = "0 9 * * *" };
        var run = new CertificationCampaignRun { TriggerSource = CertificationExecutionSources.ManualAdditional,
            EvidenceStatus = CertificationEvidenceStatuses.Complete };
        var finished = DateTimeOffset.UtcNow;

        CertificationRunCompletionUpdater.Complete(campaign, run, [], [], new(true, finished, [], [], []), finished);

        Assert.Equal(status, campaign.Status); Assert.Equal(recurrenceStatus, campaign.RecurrenceStatus);
        Assert.Equal(start, campaign.StartDate); Assert.Equal(end, campaign.EndDate);
        Assert.Equal(start, campaign.NextOccurrenceAt); Assert.Equal(4, campaign.RecurrenceRevision);
        Assert.Equal(2, campaign.RecurrenceGeneratedOccurrences); Assert.Equal(7, campaign.RecurrenceMaxOccurrences);
        Assert.Equal("0 9 * * *", campaign.Schedule);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, campaign.LastExecutionStatus);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status);
        Assert.Equal(finished, run.FinishedAt);
    }

    [Fact]
    public void CompletionCallsAccountDiscoveryAnEvaluatedItemRatherThanAnAccess()
    {
        var campaign = new CertificationCampaign();
        var run = new CertificationCampaignRun { EvidenceStatus = CertificationEvidenceStatuses.Complete };
        var finished = DateTimeOffset.UtcNow;
        var accountFinding = new CertificationEvaluation("orphan", null, 1, 2, null,
            CertificationAccessKinds.AccountDiscovery, null, "CUENTA", "Cuenta externa",
            CertificationAccessComparisonResults.Orphan, false, true, "High", "Revisar", "",
            [], []);

        var completed = CertificationRunCompletionUpdater.Complete(campaign, run, [accountFinding], [],
            new(true, finished, [], [], []), finished);

        Assert.Equal(1, run.EvaluatedCount);
        Assert.Equal(1, run.OrphanCount);
        Assert.Contains("1 ítem evaluado", completed.Message);
        Assert.DoesNotContain("accesos evaluados", completed.Message);
    }
}
