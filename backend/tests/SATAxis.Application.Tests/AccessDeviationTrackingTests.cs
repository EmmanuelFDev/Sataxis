using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDeviationTrackingTests
{
    [Fact]
    public async Task RepeatedDetectionsKeepHistoryAndVerifiedResolutionReducesUniquePendingCases()
    {
        await using var db = CreateDb();
        var start = DateTimeOffset.UtcNow.AddDays(-60);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            db.AccessDeviations.AddRange(Enumerable.Range(0, 42).Select(index => Deviation(index, cycle, start.AddDays(cycle))));
            await db.SaveChangesAsync();
        }
        Assert.Equal(42, await db.AccessDeviationCases.CountAsync());
        Assert.Equal(84, await db.AccessDeviationDetections.CountAsync());
        var queries = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
        var pending = await queries.GetPageAsync(new());
        Assert.Equal(42, pending.Total); Assert.Equal(42, pending.Kpis.Total);
        var history = await queries.GetPageAsync(new() { View = "history" });
        Assert.Equal(84, history.Total); Assert.Equal(42, history.Kpis.Unique);
        foreach (var deviation in await db.AccessDeviations.Where(x => x.TechnicalRoleId < 110).ToArrayAsync())
            deviation.Status = AccessDeviationStatuses.Remediated;
        await db.SaveChangesAsync();
        Assert.Equal(32, (await queries.GetPageAsync(new())).Total);
        Assert.Equal(84, (await queries.GetPageAsync(new() { View = "history" })).Total);
        Assert.Equal(42, (await queries.GetPageAsync(new() { View = "history", Unique = true })).Total);
        Assert.Equal(0, (await queries.GetPageAsync(new() { From = DateTimeOffset.UtcNow.AddDays(-1) })).Total);
        Assert.Equal(0, (await queries.GetPageAsync(new() { View = "history", From = DateTimeOffset.UtcNow.AddDays(-1) })).Total);
    }

    [Fact]
    public async Task PageFiltersByIdentityApplicationCampaignAndDetectionPeriod()
    {
        await using var db = CreateDb();
        var person = new Person { Id = 10, EmployeeNumber = "10", FirstName = "Ana", LastName = "Prueba", Email = "ana@example.test" };
        var otherPerson = new Person { Id = 11, EmployeeNumber = "11", FirstName = "Beto", LastName = "Prueba", Email = "beto@example.test" };
        var application = new BusinessApplication { Id = 30, Code = "APP-30", Name = "Aplicación 30" };
        var otherApplication = new BusinessApplication { Id = 31, Code = "APP-31", Name = "Aplicación 31" };
        var campaign = new CertificationCampaign { Id = 1, Code = "CAM-1", Name = "Campaña 1" };
        var otherCampaign = new CertificationCampaign { Id = 2, Code = "CAM-2", Name = "Campaña 2" };
        db.AddRange(person, otherPerson, application, otherApplication, campaign, otherCampaign);
        await db.SaveChangesAsync();

        var expected = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-2));
        expected.PersonId = person.Id;
        expected.BusinessApplicationId = application.Id;
        expected.CertificationCampaignId = campaign.Id;
        var excluded = Deviation(1, 0, DateTimeOffset.UtcNow);
        excluded.PersonId = otherPerson.Id;
        excluded.BusinessApplicationId = otherApplication.Id;
        excluded.CertificationCampaignId = otherCampaign.Id;
        db.AddRange(expected, excluded);
        await db.SaveChangesAsync();

        var page = await new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db)).GetPageAsync(new()
        {
            PersonId = person.PublicId,
            BusinessApplicationId = application.PublicId,
            CampaignId = campaign.PublicId,
            From = DateTimeOffset.UtcNow.AddDays(-3),
            To = DateTimeOffset.UtcNow.AddDays(-1)
        });

        Assert.Single(page.Items);
        Assert.Equal(expected.PublicId, page.Items[0].Id);
        Assert.Equal(1, page.Kpis.Total);
    }

    [Fact]
    public async Task ReviewAndPendingRemediationPreserveCasesAndManualDispositionsRemainDistinct()
    {
        await using var db = CreateDb();
        var first = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3));
        db.Add(first); await db.SaveChangesAsync();
        first.Status = AccessDeviationStatuses.PendingRemediation; await db.SaveChangesAsync();
        db.Add(Deviation(0, 1, DateTimeOffset.UtcNow.AddDays(-2))); await db.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.PendingRemediation, (await db.AccessDeviationCases.SingleAsync()).Status);
        first.Status = AccessDeviationStatuses.FalsePositive; await db.SaveChangesAsync();
        Assert.All(await db.AccessDeviations.ToArrayAsync(), x => Assert.Equal(AccessDeviationStatuses.FalsePositive, x.Status));
        Assert.Null((await db.AccessDeviationCases.SingleAsync()).ResolvedAt);
        Assert.Equal(2, await db.AccessDeviationDetections.CountAsync());
        var queries = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
        Assert.Equal(0, (await queries.GetPageAsync(new())).Total);
        Assert.Equal(2, (await queries.GetPageAsync(new() { View = "history", Status = "FalsePositive" })).Total);
    }

    [Fact]
    public async Task RejectingRemediationLinkedOnlyToCertificationItemRestoresTheDeviation()
    {
        await using var db = CreateDb();
        var start = DateTimeOffset.UtcNow.AddDays(-2);
        db.Add(new CertificationCampaign { Id = 1, Name = "Prueba", Code = "PRUEBA" });
        db.Add(new CertificationCampaignRun { Id = 1, CertificationCampaignId = 1, StartedAt = start, RunNumber = "RUN1" });
        var item = Item("Excess", true);
        db.Add(item);
        await db.SaveChangesAsync();

        var deviation = Deviation(0, 0, start);
        deviation.CertificationItemId = item.Id;
        deviation.CertificationCampaignId = 1;
        db.Add(deviation);
        await db.SaveChangesAsync();
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-ITEM",
            CertificationItemId = item.Id,
            Status = AccessRemediationStatuses.Created
        };
        db.Add(task);
        deviation.Status = AccessDeviationStatuses.PendingRemediation;
        await db.SaveChangesAsync();

        task.Status = AccessRemediationStatuses.Rejected;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.SingleAsync()).Status);
        Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviationCases.SingleAsync()).Status);
        Assert.Equal("Excess", (await db.CertificationItems.SingleAsync()).AccessComparisonResult);
        Assert.Single(await db.AccessDeviationDetections.ToArrayAsync());
    }

    [Fact]
    public async Task DashboardAndPendingViewCountSameUniqueProblemsIncludingAccounts()
    {
        await using var db = CreateDb();
        for (var cycle = 0; cycle < 2; cycle++)
        {
            var rows = Enumerable.Range(0, 42).Select(i => Deviation(i, cycle, DateTimeOffset.UtcNow.AddDays(-60 + cycle))).ToArray();
            rows[3].Severity = "High";
            rows[41].DeviationType = AccessDeviationTypes.OrphanAccount; rows[41].TechnicalRoleId = null;
            db.AddRange(rows); await db.SaveChangesAsync();
        }
        var dispositions = await db.AccessDeviations.Where(x => x.TechnicalRoleId < 103).ToArrayAsync();
        foreach (var row in dispositions) row.Status = row.TechnicalRoleId == 100 ? AccessDeviationStatuses.AcceptedRisk
            : row.TechnicalRoleId == 101 ? AccessDeviationStatuses.FalsePositive : AccessDeviationStatuses.Remediated;
        await db.SaveChangesAsync();
        var service = new ExecutiveDashboardQueryService(new SATAxis.Infrastructure.Persistence.EfApplicationDataSession(db),
            new SATAxis.Infrastructure.Services.AgileGovernanceStore(db),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ExecutiveDashboardQueryService>.Instance);
        var dashboard = System.Text.Json.JsonSerializer.SerializeToElement(await service.GetAsync("today", null, null, default));
        var kpis = dashboard.GetProperty("kpis");
        Assert.Equal(39, kpis.GetProperty("deviationsOpen").GetInt32());
        Assert.Equal(38, kpis.GetProperty("accessDeviationsOpen").GetInt32());
        Assert.Equal(1, kpis.GetProperty("accountDeviationsOpen").GetInt32());
        Assert.Equal(1, kpis.GetProperty("deviationsCritical").GetInt32());
        Assert.Equal(39, (await new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db)).GetPageAsync(new())).Total);
        Assert.Equal(39, dashboard.GetProperty("deviationsBySeverity").EnumerateArray().Sum(row => row.GetProperty("count").GetInt32()));
        Assert.Contains(dashboard.GetProperty("deviationsByType").EnumerateArray(), row => row.GetProperty("type").GetString() == AccessDeviationTypes.OrphanAccount);

        foreach (var type in new[] { AccessDeviationTypes.MissingRecipientAccount, AccessDeviationTypes.AmbiguousRecipientAccount })
        {
            for (var cycle = 0; cycle < 2; cycle++)
            {
                var incident = Deviation(42, cycle, DateTimeOffset.UtcNow.AddMinutes(cycle));
                incident.DeviationType = type;
                incident.TechnicalRoleId = null;
                incident.AccountId = type == AccessDeviationTypes.MissingRecipientAccount ? 21 : 22;
                incident.DeviationNumber = $"RECIPIENT-{type}-{cycle}";
                db.Add(incident);
                await db.SaveChangesAsync();
            }
        }
        var updated = System.Text.Json.JsonSerializer.SerializeToElement(await service.GetAsync("today", null, null, default))
            .GetProperty("kpis");
        Assert.Equal(41, updated.GetProperty("deviationsOpen").GetInt32());
        Assert.Equal(38, updated.GetProperty("accessDeviationsOpen").GetInt32());
        Assert.Equal(3, updated.GetProperty("accountDeviationsOpen").GetInt32());
        var pending = await new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db)).GetPageAsync(new());
        Assert.Equal(41, pending.Total);
        Assert.Equal(pending.Total, updated.GetProperty("accessDeviationsOpen").GetInt32()
            + updated.GetProperty("accountDeviationsOpen").GetInt32());
    }

    [Fact]
    public async Task OldEvidenceCannotReopenCorrectedCaseButNewEvidenceCan()
    {
        await using var db = CreateDb();
        var initial = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3));
        db.Add(initial); await db.SaveChangesAsync();
        initial.Status = AccessDeviationStatuses.Remediated; await db.SaveChangesAsync();
        var resolved = (await db.AccessDeviationCases.SingleAsync()).LastEvidenceAt;
        db.Add(Deviation(0, 1, resolved.AddDays(-1))); await db.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.Remediated, (await db.AccessDeviationCases.SingleAsync()).Status);
        db.Add(Deviation(0, 2, resolved.AddMinutes(1))); await db.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviationCases.SingleAsync()).Status);
        Assert.Null((await db.AccessDeviationCases.SingleAsync()).ResolvedAt);
        Assert.Equal(3, await db.AccessDeviationDetections.CountAsync());
        var response = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(initial);
        Assert.Contains(response.StateHistory, x => x.Status == AccessDeviationStatuses.Remediated && x.ResolvedAt.HasValue);
        Assert.Equal(AccessDeviationStatuses.Open, response.StateHistory.Last().Status);
    }

    [Fact]
    public async Task CompleteTargetEvaluationClosesOnlyMatchingCaseAndUnknownEvidenceCannotClose()
    {
        await using var db = CreateDb();
        db.TechnicalRoles.Add(new() { Id = 100, Code = "ROL", Name = "Rol", ConnectorId = 77 });
        db.CertificationCampaigns.Add(new() { Id = 1, Code = "TODO", Name = "Todo" });
        db.CertificationCampaignRuns.Add(new() { Id = 1, CertificationCampaignId = 1, RunNumber = "RUN1", StartedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        db.Add(Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3)));
        db.Add(Deviation(1, 0, DateTimeOffset.UtcNow.AddDays(-3))); await db.SaveChangesAsync();
        db.CertificationItems.Add(Item("NotEvaluable", true)); await db.SaveChangesAsync();
        Assert.Equal(2, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Open));
        db.CertificationItems.Add(Item("Compliant", false)); await db.SaveChangesAsync();
        Assert.Equal(2, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Open));
        db.CertificationItems.Add(Item("Compliant", true)); await db.SaveChangesAsync();
        Assert.Equal(1, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Closed));
        Assert.Equal(1, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Open));
        Assert.All(await db.CertificationItems.ToArrayAsync(), x => Assert.NotEmpty(x.AccessEvaluationEvidenceJson));
    }

    [Fact]
    public async Task FilteringPaginationAndStableOrderingApplyToWholeHistory()
    {
        await using var db = CreateDb();
        db.AccessDeviations.AddRange(Enumerable.Range(0, 1205).Select(index => Deviation(index, 0, DateTimeOffset.UtcNow.AddDays(-1))));
        await db.SaveChangesAsync();
        var queries = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
        var page = await queries.GetPageAsync(new() { View = "history", Page = 61, PageSize = 20 });
        Assert.Equal(1205, page.Total); Assert.Equal(5, page.Items.Count); Assert.Equal(1205, page.Kpis.Total);
        var search = await queries.GetPageAsync(new() { View = "history", Search = "Problema 1204" });
        Assert.Single(search.Items); Assert.Equal(1, search.Kpis.Total);
        Assert.Equal(0, (await queries.GetPageAsync(new() { View = "history", Severity = "Critical" })).Total);
    }

    [Fact]
    public async Task ConfirmedOppositeConditionResolvesPreviousProblemWithoutClosingCurrentProblem()
    {
        await using var db = CreateDb();
        db.Add(new TechnicalRole { Id = 100, ConnectorId = 77, Code = "ROL", Name = "Rol" });
        db.Add(new CertificationCampaign { Id = 1, Name = "Todo", Code = "TODO" });
        db.Add(new CertificationCampaignRun { Id = 1, CertificationCampaignId = 1, RunNumber = "RUN1", StartedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var previous = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3));
        previous.CertificationCampaignId = 1;
        db.Add(previous); await db.SaveChangesAsync();
        var missing = Item("Missing", true); db.Add(missing); await db.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.Closed, previous.Status);
        var current = Deviation(0, 1, DateTimeOffset.UtcNow); current.CertificationItemId = missing.Id;
        current.CertificationCampaignId = 1; current.DeviationType = AccessDeviationTypes.MissingRequiredAccess;
        db.Add(current); await db.SaveChangesAsync();
        Assert.Equal(1, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Open));
        var run = new CertificationCampaignRun { CertificationCampaignId = 1, RunNumber = "RUN2", StartedAt = DateTimeOffset.UtcNow.AddSeconds(1) };
        db.Add(run); await db.SaveChangesAsync();
        var excess = Item("Excess", true); excess.CertificationCampaignRunId = run.Id;
        db.Add(excess); await db.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.Closed, current.Status);
        Assert.Equal(2, await db.AccessDeviationDetections.CountAsync());
        Assert.Equal(new[] { "Missing", "Excess" }, await db.CertificationItems.OrderBy(x => x.Id).Select(x => x.AccessComparisonResult).ToArrayAsync());
    }

    [Fact]
    public async Task CompletingRecertificationWithPhysicalAliasKeepsExistingProblemPending()
    {
        await using var db = CreateDb();
        var connection = new TechnicalConnection { Id = 88, TechnicalPlatformId = 99, Code = "TEST", Name = "Conexión", Type = "TestData" };
        var connector = new Connector { Id = 77, TechnicalConnectionId = 88, Code = "TEST", Name = "Conector" };
        var firstRole = new TechnicalRole { Id = 100, ConnectorId = 77, Code = "ROL1", Name = "Rol 1", TechnicalAccessResourceId = 7,
            MaterializationMode = "PlatformEntitlement", Action = "SqlObjectGrant", AccessRight = "SELECT" };
        var alias = new TechnicalRole { Id = 101, ConnectorId = 77, Code = "ROL2", Name = "Rol 2", TechnicalAccessResourceId = 7,
            MaterializationMode = "PlatformEntitlement", Action = "SqlObjectGrant", AccessRight = "SELECT" };
        db.AddRange(new TechnicalPlatform { Id = 99, Code = "TEST", Name = "Plataforma" }, connection, connector, firstRole, alias,
            new CertificationCampaign { Id = 1, Code = "TODO", Name = "Todo" });
        await db.SaveChangesAsync();
        var previous = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3)); previous.PersonId = 10; previous.CertificationCampaignId = 1;
        db.Add(previous); await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = 1, RunNumber = "RUN", Status = "Running", StartedAt = DateTimeOffset.UtcNow,
            ScopeSnapshotJson = "{\"personIds\":[10],\"accountIds\":[20],\"businessApplicationIds\":[30]}",
            EvidenceSourcesJson = System.Text.Json.JsonSerializer.Serialize(new[] {
                new SATAxis.Application.Connectors.CertificationEvidenceSourceResult(connector.PublicId, "TEST", "Conector", "Test", "Completed",
                    Guid.NewGuid(), 0, 0, 0, 0, DateTimeOffset.UtcNow, "Captura exacta", AbsenceAccountIds: [20]) }) };
        db.Add(run); await db.SaveChangesAsync();
        var item = Item("Excess", true); item.PersonId = 10; item.TechnicalRoleId = alias.Id; item.CertificationCampaignRunId = run.Id;
        item.FulfillmentTargetSnapshotJson = System.Text.Json.JsonSerializer.Serialize(
            new SATAxis.Application.Certification.CertificationFulfillmentTargetSnapshot("TechnicalRole", alias.Id, "ROL2", "Rol 2",
                new SATAxis.Application.Certification.CertificationQueryOperationSnapshot("Query", 77, "TEST", "Conector", "Read", "Modelo", "Account", 30, 0, "None", "HASH")
                { AccessDefinitionFingerprint = SATAxis.Infrastructure.Services.AccessImpactService.AccessDefinitionFingerprint(connector, null, alias) }));
        db.Add(item); await db.SaveChangesAsync();
        run.Status = CertificationCampaignRunStatuses.PendingVerification; await db.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.Open, previous.Status);
        Assert.Single(await db.AccessDeviationCases.ToArrayAsync());
    }

    private static SataxisDbContext CreateDb() => new(new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task ExpiredLinkedExceptionReopensKnownProblemWithoutTreatingItAsPhysicalCorrection()
    {
        await using var db = CreateDb();
        var first = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3)); db.Add(first); await db.SaveChangesAsync();
        first.Status = AccessDeviationStatuses.AcceptedRisk; first.ResolutionNotes = "Excepción aprobada";
        db.Add(new AccessPolicyException { AccessDeviationId = first.Id, Status = "Active", ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        db.Add(Deviation(0, 1, DateTimeOffset.UtcNow)); await db.SaveChangesAsync();
        var current = await db.AccessDeviationCases.SingleAsync();
        Assert.Equal(AccessDeviationStatuses.Open, current.Status); Assert.Null(current.ResolvedAt);
        var response = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(first);
        Assert.Contains(response.StateHistory, x => x.Status == AccessDeviationStatuses.AcceptedRisk && x.Notes == "Excepción aprobada");
        Assert.Equal(2, current.DetectionCount);
    }

    [Fact]
    public async Task FrozenPhysicalDefinitionUnifiesAliasesAndDifferentDefinitionCannotCloseOldProblem()
    {
        await using var db = CreateDb();
        db.Add(new CertificationCampaign { Id = 1, Name = "Todo", Code = "TODO" });
        db.Add(new CertificationCampaignRun { Id = 1, CertificationCampaignId = 1, StartedAt = DateTimeOffset.UtcNow.AddDays(-2), RunNumber = "RUN1" });
        db.Add(new CertificationCampaignRun { Id = 2, CertificationCampaignId = 1, StartedAt = DateTimeOffset.UtcNow, RunNumber = "RUN2" });
        await db.SaveChangesAsync();
        async Task Evaluate(string fingerprint, long role, long run, string comparison)
        {
            var item = Item(comparison, true); item.TechnicalRoleId = role; item.CertificationCampaignRunId = run;
            item.FulfillmentTargetSnapshotJson = System.Text.Json.JsonSerializer.Serialize(
                new SATAxis.Application.Certification.CertificationFulfillmentTargetSnapshot("TechnicalRole", role, "ROL", "Rol",
                    new SATAxis.Application.Certification.CertificationQueryOperationSnapshot("Query", 77, "TEST", "Conector", "Read", "Modelo", "Account", 30, 0, "None", "HASH")
                    { AccessDefinitionFingerprint = fingerprint }));
            db.Add(item); await db.SaveChangesAsync();
            if (comparison == "Excess")
            {
                var deviation = Deviation(0, (int)item.Id, DateTimeOffset.UtcNow);
                deviation.CertificationItemId = item.Id; deviation.CertificationCampaignId = 1;
                deviation.TechnicalRoleId = role; db.Add(deviation); await db.SaveChangesAsync();
            }
        }
        await Evaluate("FISICO-A", 100, 1, "Excess"); await Evaluate("FISICO-A", 101, 1, "Excess");
        Assert.Equal(1, await db.AccessDeviationCases.CountAsync()); Assert.Equal(2, await db.AccessDeviationDetections.CountAsync());
        await Evaluate("FISICO-B", 100, 1, "Excess"); Assert.Equal(2, await db.AccessDeviationCases.CountAsync());
        await Evaluate("FISICO-B", 100, 2, "Compliant");
        Assert.Equal(1, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Open));
        await Evaluate("FISICO-A", 101, 2, "Compliant");
        Assert.Equal(2, await db.AccessDeviationCases.CountAsync(x => x.Status == AccessDeviationStatuses.Closed));
        Assert.Equal(3, await db.CertificationItems.CountAsync(x => x.AccessComparisonResult == "Excess"));
    }
    [Fact]
    public async Task RecertificationClosesAbsentTargetOnlyWithNewExactEvidenceWithinScope()
    {
        await using var db = CreateDb();
        var connector = new Connector { Id = 77, TechnicalConnectionId = 88, Code = "TEST", Name = "Conector de prueba" };
        db.Add(new TechnicalPlatform { Id = 99, Code = "TEST", Name = "Plataforma de prueba" });
        db.Add(new TechnicalConnection { Id = 88, TechnicalPlatformId = 99, Code = "TEST", Name = "Conexión de prueba", Type = "TestData" });
        db.Add(connector);
        var deviation = Deviation(0, 0, DateTimeOffset.UtcNow.AddDays(-3));
        deviation.PersonId = 10; db.Add(deviation); await db.SaveChangesAsync();
        var queries = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
        async Task Evaluate(long[] roles, DateTimeOffset captured, bool sufficient = true, bool discoveryIncomplete = false)
        {
            var run = new CertificationCampaignRun { CertificationCampaignId = 1,
                RunNumber = Guid.NewGuid().ToString(), Status = CertificationCampaignRunStatuses.Running,
                StartedAt = DateTimeOffset.UtcNow, EvidenceStatus = "Partial",
                ScopeSnapshotJson = System.Text.Json.JsonSerializer.Serialize(new { personIds = new[] { 10 },
                    accountIds = new[] { 20 }, businessApplicationIds = new[] { 30 }, roleIds = roles }),
                EvidenceSourcesJson = System.Text.Json.JsonSerializer.Serialize(new[] {
                    new SATAxis.Application.Connectors.CertificationEvidenceSourceResult(connector.PublicId, "TEST", "Conector", "Test",
                        "Completed", Guid.NewGuid(), 0, 0, 0, 0, captured, "Captura exacta",
                        AbsenceAccountIds: sufficient ? [20] : []) }) };
            db.Add(run); await db.SaveChangesAsync();
            if (discoveryIncomplete)
            {
                db.Add(new CertificationItem { CertificationCampaignId = 1, CertificationCampaignRunId = run.Id,
                    PersonId = 10, AccessKind = "AccountDiscovery", AccessCode = $"DISCOVERY_{connector.PublicId:N}",
                    CanonicalAccessKey = Guid.NewGuid().ToString(), AccessComparisonResult = "NotEvaluable" });
                await db.SaveChangesAsync();
            }
            run.Status = CertificationCampaignRunStatuses.PendingVerification; run.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        await Evaluate([999], DateTimeOffset.UtcNow); Assert.Equal(1, (await queries.GetPageAsync(new())).Total);
        await Evaluate([100], DateTimeOffset.UtcNow.AddDays(-4)); Assert.Equal(1, (await queries.GetPageAsync(new())).Total);
        await Evaluate([100], DateTimeOffset.UtcNow, false); Assert.Equal(1, (await queries.GetPageAsync(new())).Total);
        await Evaluate([100], DateTimeOffset.UtcNow, discoveryIncomplete: true); Assert.Equal(1, (await queries.GetPageAsync(new())).Total);
        await Evaluate([100], DateTimeOffset.UtcNow); Assert.Equal(0, (await queries.GetPageAsync(new())).Total);
        Assert.Equal(1, (await queries.GetPageAsync(new() { View = "history" })).Total);
        Assert.Equal(AccessDeviationStatuses.Closed, deviation.Status);
    }

    [Fact]
    public async Task PhysicalContextAndComparisonKeepDistinctCasesAndSeverityOrderIsSemantic()
    {
        await using var db = CreateDb();
        var date = DateTimeOffset.UtcNow.AddDays(-1);
        var cases = Enumerable.Range(0, 4).Select(i => Deviation(0, i, date)).ToArray();
        cases[0].Severity = "Critical"; cases[1].Severity = "Low"; cases[1].ConnectorId = 78;
        cases[2].Severity = "High"; cases[2].BusinessApplicationId = 31;
        cases[3].Severity = "Medium"; cases[3].DeviationType = AccessDeviationTypes.MissingRequiredAccess;
        db.AddRange(cases); await db.SaveChangesAsync();
        var queries = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
        var ordered = await queries.GetPageAsync(new() { Sort = "severity", Direction = "desc" });
        Assert.Equal(4, ordered.Total);
        Assert.Equal(new[] { "Critical", "High", "Medium", "Low" }, ordered.Items.Select(x => x.Severity));
        var repeat = Deviation(0, 4, date.AddMinutes(1)); repeat.Severity = "Critical";
        db.Add(repeat); await db.SaveChangesAsync();
        var unique = await queries.GetPageAsync(new() { View = "history", Unique = true });
        Assert.Equal(4, unique.Total); Assert.Equal(5, unique.Kpis.Total);
        Assert.Equal(2, unique.Kpis.Critical);
    }
    private static AccessDeviation Deviation(int index, int cycle, DateTimeOffset date) => new()
    {
        DeviationNumber = $"DEV-{cycle}-{index}", DeviationType = AccessDeviationTypes.UnauthorizedAccess,
        ConnectorId = 77, TechnicalRoleId = 100 + index, AccountId = 20, BusinessApplicationId = 30,
        Description = $"Problema {index}", Severity = "Medium", SourceDetectedAt = date, SourceEvidenceAt = date
    };
    private static CertificationItem Item(string comparison, bool available) => new()
    {
        CertificationCampaignId = 1, CertificationCampaignRunId = 1, AccessKind = "TechnicalRole", TechnicalRoleId = 100,
        AccountId = 20, BusinessApplicationId = 30, AccessComparisonResult = comparison, EvaluatedAt = DateTimeOffset.UtcNow,
        CanonicalAccessKey = Guid.NewGuid().ToString(), AccessEvaluationEvidenceJson = $"{{\"evidenceAvailable\":{available.ToString().ToLowerInvariant()}}}"
        , ObservedAccessSourcesJson = System.Text.Json.JsonSerializer.Serialize(new[] {
            new SATAxis.Application.Certification.CertificationObservedSource("PlatformConnector", 77, 1, "ROL", "Conector", DateTimeOffset.UtcNow, "evidencia") })
    };
}
