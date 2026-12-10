using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalListSortingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationCountsSeparateAccountFindingsFromGroupedEvaluationIncidents()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var instant = DateTimeOffset.Parse("2035-10-12T23:00:00Z");
        var people = new[] { new Person { EmployeeNumber = "CAUSE-1", FirstName = "Julián", LastName = "Martínez" },
            new Person { EmployeeNumber = "CAUSE-2", FirstName = "Federico", LastName = "Sosa" } };
        var platform = new TechnicalPlatform { Code = "CAUSE-SQL", Name = "SQL" };
        var application = new BusinessApplication { Code = "CAUSE-APP", Name = "Gestión Comercial" };
        var campaign = new CertificationCampaign { Code = "CAUSE-CAMPAIGN", Name = "Cajeros" };
        CertificationCampaignRun run;
        var recipientConnector = Guid.NewGuid();
        var evidenceConnector = Guid.NewGuid();
        await using (var setup = fixture.CreateContext())
        {
            setup.AddRange(people);
            setup.AddRange(platform, application, campaign);
            await setup.SaveChangesAsync();
            var accounts = people.Select((person, index) => new Account { PersonId = person.Id,
                TechnicalPlatformId = platform.Id, Username = $"cause-{index}" }).ToArray();
            setup.AddRange(accounts);
            await setup.SaveChangesAsync();
            run = await SeedCountedRunAsync(setup, campaign.Id, "QA-CAUSES", instant,
                [(CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.Compliant, 691),
                 (CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.Excess, 7),
                 (CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.NotEvaluable, 16),
                 (CertificationAccessKinds.PlatformAccount, CertificationAccessComparisonResults.Excess, 1)]);
            var items = await setup.CertificationItems.Where(item => item.CertificationCampaignRunId == run.Id
                && item.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable)
                .OrderBy(item => item.SequenceNumber).ToArrayAsync();
            for (var index = 0; index < items.Length; index++)
            {
                var recipientIssue = index < 4;
                var personIndex = index < 2 ? 0 : 1;
                var observed = recipientIssue && index % 2 == 1;
                var reason = recipientIssue ? "MissingRecipientAccount" : "MissingSourceEvidence";
                var item = items[index];
                item.PersonId = people[personIndex].Id;
                item.AccountId = recipientIssue && !observed ? null : accounts[personIndex].Id;
                item.BusinessApplicationId = application.Id;
                item.TechnicalPlatformId = platform.Id;
                item.IsExpectedAccess = !observed;
                item.IsObservedAccess = observed;
                item.AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new
                {
                    evaluationReasonCode = reason,
                    recipientResolution = new CertificationRecipientResolutionSnapshot("Missing", reason,
                        application.PublicId, application.Code, application.Name,
                        recipientIssue ? recipientConnector : evidenceConnector, "CONNECTOR", "Conector histórico", 0,
                        item.AccountId.HasValue ? accounts[personIndex].PublicId : null,
                        item.AccountId.HasValue ? accounts[personIndex].Username : "", "", "", "", "")
                });
            }
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser(true));
        var list = await service.ListRunsAsync(instant.AddMinutes(-1), instant.AddMinutes(1));
        var detail = Assert.IsType<CertificationCampaignRunResult>(await service.GetRunAsync(run.PublicId));
        var live = await service.GetRunLiveAsync(run.PublicId);
        var latest = await service.GetLatestRunForCampaignAsync(campaign.PublicId);
        foreach (var summary in new[] { Assert.Single(list.Items), detail.Run, live!.Run, latest! })
        {
            Assert.Equal(714, summary.AccessCount);
            Assert.Equal(691, summary.CompliantAccessCount);
            Assert.Equal(8, summary.DeviationCount);
            Assert.Equal(3, summary.IncidentCount);
        }
        Assert.Equal(8, list.PeriodDeviationCount);
        Assert.Equal(8, list.CurrentDeviationCount);
        Assert.Equal(7, detail.Overview!.AccessFindings);
        Assert.Equal(1, detail.Overview.NonAccessFindings);
        Assert.Equal(3, detail.Incidents!.Count);
        Assert.Equal(new[] { 2, 2, 12 }, detail.Incidents.Select(row => row.Incident.AffectedAccessCount).Order());
        Assert.Equal(3, detail.Overview!.IncidentGroups.Sum(group => group.IncidentCount));
        Assert.Equal(16, detail.Overview.NotEvaluableAccesses);
        Assert.Equal(698, detail.Overview.EvaluatedAccesses);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationExecutionSeparatesAccessesFromIncidentsAndSortsTheirPersistedCounts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        // La matriz previa también debe seguir ordenando antes de paginar.
        await VerifyCampaignExecutionSortingAsync(fixture.Options);
        var instant = DateTimeOffset.Parse("2035-10-12T21:45:50Z");
        Guid campaignId;
        CertificationCampaignRun[] runs;
        await using (var setup = fixture.CreateContext())
        {
            var campaign = new CertificationCampaign { Code = "QA-COUNTS", Name = "Cajeros", Status = CertificationCampaignStatuses.Completed };
            setup.Add(campaign);
            await setup.SaveChangesAsync();
            campaignId = campaign.PublicId;
            runs = [
                await SeedCountedRunAsync(setup, campaign.Id, "QA-714", instant,
                    [(CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.Compliant, 678),
                     (CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.Excess, 7),
                     (CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.NotEvaluable, 29),
                     (CertificationAccessKinds.AccountDiscovery, CertificationAccessComparisonResults.NotEvaluable, 159),
                     (CertificationAccessKinds.EvidenceCoverage, CertificationAccessComparisonResults.NotEvaluable, 10)]),
                await SeedCountedRunAsync(setup, campaign.Id, "QA-20", instant.AddSeconds(1),
                    [(CertificationAccessKinds.TechnicalPermission, CertificationAccessComparisonResults.Compliant, 19),
                     (CertificationAccessKinds.TechnicalRole, CertificationAccessComparisonResults.Compliant, 1),
                     (CertificationAccessKinds.AccountDiscovery, CertificationAccessComparisonResults.NotEvaluable, 899),
                     (CertificationAccessKinds.PlatformAccount, CertificationAccessComparisonResults.Compliant, 1)]),
                await SeedCountedRunAsync(setup, campaign.Id, "QA-INCIDENTS", instant.AddSeconds(2),
                    [(CertificationAccessKinds.AccountDiscovery, CertificationAccessComparisonResults.NotEvaluable, 30)])
            ];
        }

        await using var db = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser(true));
        var page = await service.ListRunsAsync(instant.AddMinutes(-1), instant.AddMinutes(1), sortBy: "totalItems", sortDir: "desc");
        Assert.Equal(runs.Select(run => run.PublicId), page.Items.Select(run => run.Id));
        var first = page.Items[0];
        Assert.Equal(883, first.TotalItems);
        Assert.Equal(714, first.AccessCount);
        // Los 29 no evaluables sin contexto compartido también son causas independientes.
        Assert.Equal(198, first.IncidentCount);
        Assert.Equal(678, first.CompliantAccessCount);
        Assert.Equal(920, page.Items[1].TotalItems);
        Assert.Equal(20, page.Items[1].AccessCount);
        Assert.Equal(899, page.Items[1].IncidentCount);
        Assert.Equal(21, page.Items[1].CompliantCount);
        Assert.Equal(20, page.Items[1].CompliantAccessCount);
        Assert.Equal(0, page.Items[2].AccessCount);

        foreach (var (field, expected) in new[]
        {
            ("totalItems", new[] { runs[2].PublicId, runs[1].PublicId, runs[0].PublicId }),
            ("compliantCount", new[] { runs[2].PublicId, runs[1].PublicId, runs[0].PublicId })
        })
        {
            var ordered = new List<Guid>();
            for (var number = 1; number <= 3; number++)
                ordered.Add(Assert.Single((await service.ListRunsAsync(instant.AddMinutes(-1), instant.AddMinutes(1),
                    page: number, pageSize: 1, sortBy: field, sortDir: "asc")).Items).Id);
            Assert.Equal(expected, ordered);
        }

        var detail = Assert.IsType<CertificationCampaignRunResult>(await service.GetRunAsync(runs[0].PublicId));
        Assert.Equal(714, detail.Run.AccessCount);
        Assert.Equal(198, detail.Run.IncidentCount);
        Assert.Equal(detail.Run.IncidentCount, detail.Incidents!.Count);
        Assert.Equal(detail.Run.IncidentCount, detail.Overview!.IncidentGroups.Sum(group => group.IncidentCount));
        Assert.NotNull(detail.Overview);
        Assert.Equal(714, detail.Overview.TotalAccesses);
        Assert.Equal(685, detail.Overview.EvaluatedAccesses);
        Assert.Equal(29, detail.Overview.NotEvaluableAccesses);
        var latest = await service.GetLatestRunForCampaignAsync(campaignId);
        Assert.NotNull(latest);
        Assert.Equal(0, latest.AccessCount);
        Assert.Equal(30, latest.IncidentCount);
        var live = await service.GetRunLiveAsync(runs[1].PublicId);
        Assert.NotNull(live);
        Assert.Equal(20, live.Run.AccessCount);
        Assert.Equal(899, live.Run.IncidentCount);
    }

    private static async Task<CertificationCampaignRun> SeedCountedRunAsync(SataxisDbContext db,
        long campaignId, string number, DateTimeOffset instant, (string Kind, string Result, int Count)[] groups)
    {
        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaignId, RunNumber = number, StartedAt = instant,
            FinishedAt = instant.AddSeconds(30), Status = CertificationCampaignRunStatuses.PendingVerification,
            TotalItems = groups.Sum(group => group.Count),
            CompliantCount = groups.Where(group => group.Result == CertificationAccessComparisonResults.Compliant).Sum(group => group.Count)
        };
        db.Add(run);
        await db.SaveChangesAsync();
        var sequence = 0;
        foreach (var group in groups)
        for (var index = 0; index < group.Count; index++)
            db.CertificationItems.Add(new CertificationItem
            {
                CertificationCampaignId = campaignId, CertificationCampaignRunId = run.Id,
                SequenceNumber = ++sequence, CanonicalAccessKey = $"{number}-{sequence}",
                AccessKind = group.Kind, AccessComparisonResult = group.Result,
                AccessCode = $"{number}-{sequence}", AccessDisplayName = $"Elemento {sequence}",
                EvaluatedAt = instant
            });
        await db.SaveChangesAsync();
        return run;
    }
}
