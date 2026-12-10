using System.Data.Common;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Agile;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class RequestedCatalogPerformanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AccessTaskJoinsKeepDirectOverridesItemFallbacksEmptyNamesAndPagingOrder()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var ada = new Person { EmployeeNumber = "JOIN-A", FirstName = "Ada" };
        var zeta = new Person { EmployeeNumber = "JOIN-Z", FirstName = "Zeta" };
        var platform = new TechnicalPlatform { Code = "JOIN", Name = "Plataforma" };
        var appA = new BusinessApplication { Code = "JOIN-A", Name = "Alfa" };
        var appZ = new BusinessApplication { Code = "JOIN-Z", Name = "Zeta" };
        var roleA = new TechnicalRole { Code = "JOIN-A", Name = "Rol Alfa" };
        var roleZ = new TechnicalRole { Code = "JOIN-Z", Name = "Rol Zeta" };
        var campaign = new CertificationCampaign { Code = "JOIN", Name = "Campaña" };
        db.AddRange(ada, zeta, platform, appA, appZ, roleA, roleZ, campaign); await db.SaveChangesAsync();
        var accountA = new Account { Username = "a", TechnicalPlatformId = platform.Id };
        var accountZ = new Account { Username = "z", TechnicalPlatformId = platform.Id };
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "JOIN" };
        db.AddRange(accountA, accountZ, run); await db.SaveChangesAsync();
        var itemA = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 1, CanonicalAccessKey = "JOIN-A", PersonId = ada.Id, AccountId = accountA.Id, BusinessApplicationId = appZ.Id, TechnicalRoleId = roleZ.Id };
        var itemZ = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 2, CanonicalAccessKey = "JOIN-Z", PersonId = zeta.Id, AccountId = accountZ.Id, BusinessApplicationId = appA.Id, TechnicalRoleId = roleA.Id };
        db.AddRange(itemA, itemZ); await db.SaveChangesAsync();
        var rows = Enumerable.Range(1, 4).Select(i => new AccessRemediationTask
            { TaskNumber = $"JOIN-{i}", Status = AccessRemediationStatuses.Verified, IsDryRunOnly = true }).ToArray();
        rows[0].CertificationItemId = itemA.Id;
        rows[1].CertificationItemId = itemZ.Id; rows[1].PersonId = ada.Id;
        rows[2].CertificationItemId = itemA.Id; rows[2].PersonId = zeta.Id;
        rows[2].BusinessApplicationId = appA.Id; rows[2].TechnicalRoleId = roleA.Id;
        db.AddRange(rows); await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var first = await service.ListOperationalPageAsync(new(SortBy: "personAccount", SortDir: "asc"), 1, 2);
        var second = await service.ListOperationalPageAsync(new(SortBy: "personAccount", SortDir: "asc"), 2, 2);
        Assert.Equal(rows.Take(2).Select(row => row.PublicId), first.Items.Select(row => row.Id));
        Assert.Equal(rows.Skip(2).Select(row => row.PublicId), second.Items.Select(row => row.Id));
        var descending = await service.ListOperationalPageAsync(new(SortBy: "personAccount", SortDir: "desc"), 1, 2);
        Assert.Equal(new[] { rows[2].PublicId, rows[1].PublicId }, descending.Items.Select(row => row.Id));
        var byApplication = await service.ListOperationalPageAsync(new(SortBy: "applicationAccess", SortDir: "asc"), 1, 2);
        Assert.Equal(new[] { rows[1].PublicId, rows[2].PublicId }, byApplication.Items.Select(row => row.Id));
        Assert.Equal(4, first.Total); Assert.Equal(4, first.Totals.Verified); Assert.False(db.ChangeTracker.HasChanges());
        foreach (var (alias, expected) in new[] { ("person", first), ("application", byApplication) })
        {
            var aliased = await service.ListOperationalPageAsync(new(SortBy: alias, SortDir: "asc"), 1, 2);
            Assert.Equal(expected.Items.Select(row => row.Id), aliased.Items.Select(row => row.Id));
        }
        db.AddRange(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = rows[0].Id,
                JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = "Completed", ProgressPercent = 10 },
            new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = rows[1].Id,
                JobType = ExecutionQueueTypes.GrantPermission, Status = "Completed", ProgressPercent = 70 });
        await db.SaveChangesAsync();
        db.AddRange(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = rows[0].Id,
                JobType = ExecutionQueueTypes.AccessRemediationObservation, Status = "Completed", ProgressPercent = 99 },
            new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = rows[0].Id, IsDeleted = true,
                JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = "Completed", ProgressPercent = 100 });
        await db.SaveChangesAsync();
        var byProgress = await service.ListOperationalPageAsync(new(SortBy: "executionProgressPercent", SortDir: "desc"), 1, 2);
        Assert.Equal(new[] { rows[1].PublicId, rows[0].PublicId }, byProgress.Items.Select(row => row.Id));
        Assert.Equal(new[] { 70, 10 }, byProgress.Items.Select(row => row.ExecutionProgressPercent));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TechnicalPendingReuseKeepsOwnOperationalAndMixedContextTasks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var ownRole = new TechnicalRole { Code = "REUSE-OWN", Name = "Sólo tareas propias" };
        var mixedRole = new TechnicalRole { Code = "REUSE-MIXED", Name = "Tareas propias y relacionadas" };
        db.AddRange(ownRole, mixedRole); await db.SaveChangesAsync();
        var operation = new TechnicalRoleOperation { TechnicalRoleId = mixedRole.Id, OperationType = "Query" };
        db.Add(operation); await db.SaveChangesAsync();
        var root = new ExecutionQueueItem { EntityType = nameof(TechnicalRole), EntityId = mixedRole.Id,
            JobType = ExecutionQueueTypes.RoleModelApplication, Status = "Completed", EntitySequence = 1 };
        db.AddRange(root, new ExecutionQueueItem { EntityType = nameof(TechnicalRole), EntityId = ownRole.Id,
            JobType = ExecutionQueueTypes.RoleModelApplication, Status = "Failed", EntitySequence = 1, ErrorMessage = "Fallo histórico" },
            new ExecutionQueueItem { EntityType = nameof(TechnicalRole), EntityId = ownRole.Id,
                JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, Status = "Queued" });
        await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { EntityType = nameof(TechnicalRoleOperation), EntityId = operation.Id,
            JobType = ExecutionQueueTypes.RoleModelApplication, Status = "Queued", ParentExecutionQueueItemId = root.Id });
        await db.SaveChangesAsync();
        var owners = new Dictionary<long, Guid> { [ownRole.Id] = ownRole.PublicId, [mixedRole.Id] = mixedRole.PublicId };
        var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(TechnicalRole), owners);
        var complete = await EntityPendingOperationSummaryQuery.VisibleAsync(db, nameof(TechnicalRole), owners, own, CancellationToken.None);
        var reused = await EntityPendingOperationSummaryQuery.VisibleAsync(db, nameof(TechnicalRole), owners, own, CancellationToken.None, ownAlreadyProjected: true);
        Assert.Equal(JsonSerializer.Serialize(complete), JsonSerializer.Serialize(reused));
        Assert.NotEmpty(reused[ownRole.Id]); Assert.NotEmpty(reused[mixedRole.Id]); Assert.False(db.ChangeTracker.HasChanges());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AgileKeyPagesKeepCompleteSubtreesDuplicateParentNamesAndGlobalOrdering()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var tribes = Enumerable.Range(0, 121).Select(i => new AgileTribe
        { Code = $"PAGE-TR-{i:D3}", Name = i < 2 ? "Duplicada" : i % 2 == 0 ? $"Árbol {i:D3}" : $"Zeta {i:D3}", Status = i % 3 == 0 ? "Inactivo" : "Activo" }).ToArray();
        db.AddRange(tribes); await db.SaveChangesAsync();
        db.AddRange(tribes.Select((tribe, i) => new AgileSquad
        { Code = $"PAGE-SQ-{i:D3}", Name = $"Equipo {120-i:D3}", TribeId = tribe.Id, Status = i % 2 == 0 ? "Inactivo" : "Activo" }));
        db.AddRange(new AgileChapter { Code = "PAGE-CH", Name = "Capítulo" }, new AgileGuild { Code = "PAGE-GU", Name = "Gremio" });
        await db.SaveChangesAsync();
        var service = new AgileEnterpriseService(db, null!);
        foreach (var (search, status, kind, sort, direction, page, size) in new[]
        {
            ("", "", "", "kind", "asc", 1, 2), ("", "", "", "kind", "desc", 9999, 25),
            ("", "", "Tribe", "name", "desc", 2, 25), ("", "", "Squad", "status", "asc", 1, 25),
            ("", "", "Chapter", "name", "asc", 1, 25), ("", "", "inexistente", "name", "asc", 1, 25),
            ("Árbol", "", "", "name", "asc", 1, 25), ("", "Inactivo", "", "status", "desc", 1, 25),
            ("", "", " Tribe ", "kind", "asc", 1, 25), ("", "", "", " kind ", "asc", 1, 25)
        })
        {
            var all = new List<AgileTransverseNode>();
            foreach (var family in AgileStructureKinds.All)
            for (var part = 1; ; part++)
            {
                var oldPage = await service.SearchStructuresAsync(family, search, part, 100, status: status);
                foreach (var row in oldPage.Items)
                    all.Add(new($"{row.Kind}:{row.Id}", row.Kind, row.Id, row.Code, row.Name,
                        row.Kind == "Squad" ? all.FirstOrDefault(parent => parent.Kind == "Tribe"
                            && parent.Name.Equals(row.ParentName, StringComparison.OrdinalIgnoreCase))?.Key ?? "" : "",
                        row.OwnerName, row.Status, row.MemberCount, row.StructureRoleConfigurationCount, row.PendingChangeCount)
                    { GovernedOperations = row.GovernedOperations, PendingOperations = row.PendingOperations });
                if (part * oldPage.PageSize >= oldPage.Total) break;
            }
            var filtered = AgileEnterpriseService.SortOverviewNodes(AgileEnterpriseService.FilterOverviewNodesByKind(all, kind), sort, direction);
            var expected = AgileEnterpriseService.PaginateOverviewNodes(filtered, page, size);
            var actual = await service.GetOverviewAsync(search, status: status, kind: kind, sortBy: sort, sortDir: direction, page: page, pageSize: size);
            Assert.Equal(expected.Total, actual.Total); Assert.Equal(expected.Page, actual.Page);
            Assert.Equal(expected.PageSize, actual.PageSize);
            Assert.Equal(JsonSerializer.Serialize(expected.Nodes), JsonSerializer.Serialize(actual.Nodes));
            Assert.False(db.ChangeTracker.HasChanges());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AccessTaskPageKeepsSourceLabelsWithoutReadingCertificationBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long taskId; Guid runId, personId;
        await using (var setup = fixture.CreateContext())
        {
            var person = new Person { EmployeeNumber = "PAGE-ACCESS", FirstName = "Ana", LastName = "Prueba" };
            var campaign = new CertificationCampaign { Code = "PAGE-ACCESS", Name = "Campaña de prueba" };
            setup.AddRange(person, campaign); await setup.SaveChangesAsync(); personId = person.PublicId;
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EJECUCION-GRANDE",
                ScopeSnapshotJson = "{\"scope\":\"" + new string('x', 2_000_000) + "\"}" };
            setup.Add(run); await setup.SaveChangesAsync(); runId = run.PublicId;
            var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = 1, PersonId = person.Id, Criticality = "High",
                AccessEvaluationEvidenceJson = "{\"evidence\":\"" + new string('x', 1_000_000) + "\"}" };
            setup.Add(item); await setup.SaveChangesAsync();
            var task = new AccessRemediationTask { TaskNumber = "PAGE-ACCESS", CertificationCampaignId = campaign.Id,
                CertificationItemId = item.Id, Status = AccessRemediationStatuses.Verified, IsDryRunOnly = true };
            setup.Add(task); await setup.SaveChangesAsync(); taskId = task.Id;
        }
        var commands = new Commands();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(commands).Options);
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var page = await new AccessRemediationTaskService(db, null!, null!, null!).ListOperationalPageAsync(new(), 1, 100);
        var row = Assert.Single(page.Items);
        Assert.Equal(1, page.Total); Assert.Equal(1, page.Totals.Persons); Assert.Equal(1, page.Totals.Verified);
        Assert.Equal(runId, row.CertificationCampaignRunId); Assert.Equal("EJECUCION-GRANDE", row.RunNumber);
        Assert.Equal(personId, row.PersonId); Assert.Equal("Ana Prueba", row.Person); Assert.Equal("High", row.Criticality);
        Assert.DoesNotContain(commands.Text, sql => sql.Contains("ScopeSnapshotJson") || sql.Contains("AccessEvaluationEvidenceJson"));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 500_000);
        Assert.False(db.ChangeTracker.HasChanges()); Assert.True(taskId > 0);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ExpirationCapabilitiesReadOnlyTheirSourcesAndKeepStateAndVersionBlocks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var at = DateTimeOffset.UtcNow.AddDays(10);
        long wantedId, inactiveId;
        await using (var setup = fixture.CreateContext())
        {
            var wanted = new AgileRole { Code = "EXP-WANTED", Name = "Solicitado", Status = "Activo", ValidTo = at };
            var inactive = new AgileRole { Code = "EXP-INACTIVE", Name = "Inactivo", Status = "Inactivo", ValidTo = at };
            setup.AddRange(wanted, inactive);
            setup.AddRange(Enumerable.Range(0, 100).Select(i => new AgileRole { Code = $"EXP-OTHER-{i}", Name = "Otro", ValidTo = at }));
            await setup.SaveChangesAsync(); wantedId = wanted.Id; inactiveId = inactive.Id;
        }
        var commands = new Commands();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(commands).Options);
        ExecutionQueueItem Task(long id, long source, DateTimeOffset date, string state = "Scheduled") => new()
        { Id = id, EntityId = source, EntityType = $"AgileExpiration:AgileRole:{date.UtcDateTime.Ticks}", Status = state,
            PayloadJson = "{\"sourceType\":\"AgileRole\"}" };
        var result = await new AgileExpirationService(db).ExtensionBlockReasonsAsync(
            [Task(1, wantedId, at), Task(2, wantedId, at.AddSeconds(-1)), Task(3, inactiveId, at), Task(4, wantedId, at, "Completed")], CancellationToken.None);
        Assert.Equal("", result[1]); Assert.Contains("cambió", result[2]);
        Assert.Contains("no está activa", result[3]); Assert.Contains("estado actual", result[4]);
        Assert.DoesNotContain(commands.Text, sql => sql.Contains("[Name]") || sql.Contains("[PayloadJson]") || sql.Contains("[CreatedAt]"));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    private sealed class Commands : DbCommandInterceptor
    {
        internal List<string> Text { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Text.Add(command.CommandText); return ValueTask.FromResult(result); }
    }
}
