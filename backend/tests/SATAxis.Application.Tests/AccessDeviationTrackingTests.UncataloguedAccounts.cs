using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDeviationTrackingTests
{
    [Theory]
    [InlineData("valid", true)]
    [InlineData("missing-external-account", true)]
    [InlineData("present", false)]
    [InlineData("partial", false)]
    [InlineData("ambiguous", false)]
    [InlineData("scope", false)]
    [InlineData("type", false)]
    [InlineData("applications", false)]
    [InlineData("older", false)]
    [InlineData("company", false)]
    [InlineData("inherited", false)]
    [InlineData("person", false)]
    [InlineData("reference", false)]
    [InlineData("unavailable", false)]
    public async Task UncataloguedAccountClosureRequiresFreshExactCompleteEvidence(string scenario, bool closes)
    {
        await using var db = CreateDb();
        var (deviation, personId) = await SeedUncataloguedDeviationAsync(db, scenario == "reference");
        var detections = await db.AccessDeviationDetections.CountAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = 1, RunNumber = "NUEVA",
            Status = CertificationCampaignRunStatuses.Running, StartedAt = DateTimeOffset.UtcNow,
            CompanyIdSnapshot = scenario == "company" ? 999 : null };
        db.Add(run); await db.SaveChangesAsync();
        var execution = new AccountDiscoveryExecution { CertificationCampaignRunId = run.Id, ConnectorId = 77,
            ExternalScope = scenario == "scope" ? "otro" : "ambito", ExternalAccountIdType = scenario == "type" ? "Other" : "SID",
            EnumerationComplete = scenario != "partial", StartedAt = scenario == "older" ? DateTimeOffset.UtcNow.AddDays(-5) : run.StartedAt,
            FinishedAt = DateTimeOffset.UtcNow, Status = "Complete", Error = scenario == "unavailable" ? "Sin lectura" : "",
            InheritedExecutionId = scenario == "inherited" ? Guid.NewGuid() : null,
            ApplicationIdsJson = scenario == "applications" ? JsonSerializer.Serialize(new[] { Guid.NewGuid() }) : "[]",
            PersonCoverageJson = JsonSerializer.Serialize(new[] { new AccountDiscoveryCoverage(
                scenario == "person" ? Guid.NewGuid() : personId, Guid.NewGuid(), [],
                scenario == "ambiguous" ? "Ambiguous" : scenario == "missing-external-account" ? "MissingExternalAccount" : "Complete", "", "Custom", 0, 0) }) };
        db.Add(execution); await db.SaveChangesAsync();
        if (scenario != "present")
            db.Add(new AccountDiscoveryObservation { AccountDiscoveryExecutionId = execution.Id,
                ExternalAccountId = "SID-original", AccountName = "cuenta", Status = AccountDiscoveryEvidenceStatuses.HistoricalAccountAbsent });
        await db.SaveChangesAsync();
        run.Status = CertificationCampaignRunStatuses.PendingVerification; run.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(closes ? AccessDeviationStatuses.Closed : AccessDeviationStatuses.Open, deviation.Status);
        Assert.Equal(detections, await db.AccessDeviationDetections.CountAsync());
        Assert.Equal("Excess", (await db.CertificationItems.SingleAsync()).AccessComparisonResult);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        if (closes)
        {
            var tracking = await db.AccessDeviationCases.SingleAsync();
            Assert.NotNull(tracking.ResolvedAt);
            Assert.Contains(run.PublicId.ToString(), tracking.StateHistoryJson, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("identificador externo", tracking.ResolutionNotes);
        }
    }

    private static async Task<(AccessDeviation Deviation, Guid PersonId)> SeedUncataloguedDeviationAsync(SataxisDbContext db, bool invalidReference = false)
    {
        var person = new Person { Id = 10, EmployeeNumber = "QA", FirstName = "Persona", LastName = "Prueba" };
        db.AddRange(person, new TechnicalPlatform { Id = 99 }, new TechnicalConnection { Id = 88, TechnicalPlatformId = 99 },
            new Connector { Id = 77, TechnicalConnectionId = 88 }, new CertificationCampaign { Id = 1 });
        var run = new CertificationCampaignRun { CertificationCampaignId = 1, RunNumber = "ANTERIOR",
            StartedAt = DateTimeOffset.UtcNow.AddDays(-3), Status = CertificationCampaignRunStatuses.Running };
        db.Add(run); await db.SaveChangesAsync();
        var execution = new AccountDiscoveryExecution { CertificationCampaignRunId = run.Id, ConnectorId = 77,
            ExternalScope = "ambito", ExternalAccountIdType = "SID" };
        db.Add(execution); await db.SaveChangesAsync();
        var observation = new AccountDiscoveryObservation { AccountDiscoveryExecutionId = execution.Id,
            PersonId = person.Id, ExternalAccountId = "SID-original", AccountName = "cuenta", Status = "Uncatalogued" };
        db.Add(observation); await db.SaveChangesAsync();
        var item = new CertificationItem { CertificationCampaignId = 1, CertificationCampaignRunId = run.Id,
            PersonId = person.Id, AccessKind = "PlatformAccount", AccessComparisonResult = "Excess",
            ObservedAccessSourcesJson = JsonSerializer.Serialize(new[] { new CertificationObservedSource("PlatformAccount", 77, null,
                observation.ExternalAccountId, "Conector", run.StartedAt,
                invalidReference ? "otra referencia" : $"account-discovery-observation:{observation.PublicId}") }) };
        db.Add(item); await db.SaveChangesAsync();
        var deviation = new AccessDeviation { DeviationNumber = "QA-CUENTA", PersonId = person.Id, ConnectorId = 77,
            CertificationCampaignId = 1, CertificationItemId = item.Id, DeviationType = AccessDeviationTypes.UnauthorizedAccess,
            SourceEvidenceAt = run.StartedAt, SourceDetectedAt = run.StartedAt };
        db.Add(deviation); await db.SaveChangesAsync();
        return (deviation, person.PublicId);
    }
}
