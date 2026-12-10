using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task CompletedAgilePopulationPreservesScopeForChildrenAndRetriesSql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Prueba SQL aislada de finalización de población Agile y ejecución individual");
            var db = fixture.Db;
            var people = await db.Persons.AsNoTracking().Where(x => x.EmploymentStatus == "Active")
                .OrderBy(x => x.Id).Take(2).ToArrayAsync();
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => x.Status == "Active")
                .OrderBy(x => x.Id).Take(2).ToArrayAsync();
            Assert.Equal(2, people.Length);
            Assert.Equal(2, permissions.Length);
            var sourceId = await db.AgileTribes.Select(x => x.Id).FirstAsync();
            var scope = new PolicyAccessReconciliationScope([], [], [permissions[0].Id],
                ReconcileRemovedTargets: false, GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
            var taskIds = await db.AccessRemediationTasks.Select(x => x.Id).OrderBy(x => x).ToArrayAsync();
            var originCount = await db.Set<AccessRemediationTaskOrigin>().CountAsync();
            await using var services = CreateReconciliationRuntimeServices(options);
            var queueService = new ExecutionQueueService(db);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), queueService);
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db),
                null!, null!, null!, null!, null!, executionQueue: queueService);

            foreach (var eventType in new[] { "AgileActivation", "AgileValidityExtension", "AgileExpiration" })
            {
                var payload = JsonSerializer.Serialize(new
                {
                    entityType = eventType, entityId = sourceId, sourceType = nameof(AgileTribe),
                    personIds = people.Select(x => x.Id).ToArray(), execute = true, dryRun = false
                });
                var parent = new ExecutionQueueItem
                {
                    QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    EntityType = $"{eventType}:{nameof(AgileTribe)}:{DateTime.UtcNow.Ticks}", EntityId = sourceId,
                    PayloadJson = payload, Status = ExecutionQueueStatuses.Running, Attempts = 1,
                    LockedByWorkerName = "PruebaPadreAgile", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
                };
                var checkpoint = new PolicyAccessReconciliationCheckpoint(parent.EntityType, sourceId,
                    new Dictionary<long, PolicyAccessReconciliationScope> { [people[0].Id] = scope });
                parent.ResultJson = checkpoint.Write("{\"approved\":true}");
                db.Add(parent);
                await db.SaveChangesAsync();
                await using var parentRuntime = CreateReconciliationRuntime(services, parent.Id, parent.LockedByWorkerName);
                var parentContext = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(parent.Id))!,
                    QueuePayload.Parse(payload), parentRuntime);
                var resultJson = JsonSerializer.Serialize(await handler.HandleAsync(parentContext, default));
                using (var result = JsonDocument.Parse(resultJson))
                {
                    Assert.Equal(1, result.RootElement.GetProperty("queued").GetInt32());
                    Assert.Equal(0, result.RootElement.GetProperty("failed").GetInt32());
                }
                db.ChangeTracker.Clear();
                await queueService.CompleteOwnedByInternalIdAsync(parent.Id, "PruebaPadreAgile",
                    new CompleteExecutionQueueItemRequest(true, resultJson));
                db.ChangeTracker.Clear();
                await using (var verification = new SataxisDbContext(options))
                {
                    var storedParent = await verification.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
                    Assert.Equal(ExecutionQueueStatuses.Completed, storedParent.Status);
                    var retained = PolicyAccessReconciliationCheckpoint.Read(storedParent.ResultJson);
                    Assert.NotNull(retained);
                    Assert.Equal(parent.EntityType, retained.EntityType);
                    Assert.Equal(people[0].Id, Assert.Single(retained.PersonScopes).Key);
                    Assert.Equal(new[] { permissions[0].Id }, retained.PersonScopes[people[0].Id].TechnicalPermissionIds);
                }

                var child = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == parent.Id);
                Assert.Equal(people[0].Id, child.EntityId);
                child.Status = ExecutionQueueStatuses.Running;
                child.Attempts = 1;
                child.LockedByWorkerName = "PruebaHijoAgile";
                child.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                await db.SaveChangesAsync();
                await using var childRuntime = CreateReconciliationRuntime(services, child.Id, child.LockedByWorkerName);
                var childContext = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(child.Id))!,
                    QueuePayload.Parse(child.PayloadJson), childRuntime);
                var childResult = JsonSerializer.SerializeToElement(await handler.HandleAsync(childContext, default));
                Assert.True(childResult.GetProperty("success").GetBoolean());

                // Un resultado posterior no reemplaza el alcance original por otros destinatarios o permisos.
                db.ChangeTracker.Clear();
                var replacement = new PolicyAccessReconciliationCheckpoint(parent.EntityType, sourceId,
                    new Dictionary<long, PolicyAccessReconciliationScope>
                    {
                        [people[1].Id] = scope with { TechnicalPermissionIds = [permissions[1].Id] }
                    }).Write(resultJson);
                await queueService.CompleteByInternalIdAsync(parent.Id, new CompleteExecutionQueueItemRequest(true, replacement));
                db.ChangeTracker.Clear();
                var retryContext = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(child.Id))!,
                    QueuePayload.Parse(child.PayloadJson), childRuntime);
                Assert.True(JsonSerializer.SerializeToElement(await handler.HandleAsync(retryContext, default))
                    .GetProperty("success").GetBoolean());
            }
            await using var finalVerification = new SataxisDbContext(options);
            Assert.Equal(taskIds, await finalVerification.AccessRemediationTasks.Select(x => x.Id).OrderBy(x => x).ToArrayAsync());
            Assert.Equal(originCount, await finalVerification.Set<AccessRemediationTaskOrigin>().CountAsync());
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba padre/hijo.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task AgileScheduledCheckpointUsesQueueIdentityAndFrozenPopulationSql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Prueba SQL aislada del Worker y causas Agile de vigencia");
            var db = fixture.Db;
            var people = await db.Persons.AsNoTracking().Where(x => x.EmploymentStatus == "Active")
                .OrderBy(x => x.Id).Take(2).ToArrayAsync();
            Assert.Equal(2, people.Length);
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => x.Status == "Active")
                .OrderBy(x => x.Id).Take(2).ToArrayAsync();
            Assert.Equal(2, permissions.Length);
            var scope = new PolicyAccessReconciliationScope([], [], [permissions[0].Id],
                ReconcileRemovedTargets: false, GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
            var taskIds = await db.AccessRemediationTasks.Select(x => x.Id).OrderBy(x => x).ToArrayAsync();
            var originCount = await db.Set<AccessRemediationTaskOrigin>().CountAsync();
            var sources = new (string Type, long Id)[]
            {
                (nameof(AgileTribe), await db.AgileTribes.Select(x => x.Id).FirstAsync()),
                (nameof(AgileSquad), await db.AgileSquads.Select(x => x.Id).FirstAsync()),
                (nameof(AgileChapter), await db.AgileChapters.Select(x => x.Id).FirstAsync()),
                (nameof(AgileGuild), await db.AgileGuilds.Select(x => x.Id).FirstAsync()),
                (nameof(AgileRole), await db.AgileRoles.Select(x => x.Id).FirstAsync()),
                (nameof(AgileStructureRoleConfiguration), await db.AgileStructureRoleConfigurations.Select(x => x.Id).FirstAsync()),
                (nameof(PersonAgileRoleAssignment), await db.PersonAgileRoleAssignments.Select(x => x.Id).FirstAsync())
            };
            await using var services = CreateReconciliationRuntimeServices(options);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!);

            foreach (var eventType in new[] { "AgileActivation", "AgileValidityExtension", "AgileExpiration" })
            foreach (var source in sources)
            {
                var payload = JsonSerializer.Serialize(new
                {
                    entityType = eventType, entityId = source.Id, sourceType = source.Type,
                    personIds = people.Select(x => x.Id).ToArray(), execute = true, dryRun = false
                });
                var queue = new ExecutionQueueItem
                {
                    QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    EntityType = $"{eventType}:{source.Type}:{DateTime.UtcNow.Ticks}", EntityId = source.Id,
                    PayloadJson = payload, Status = "Running", Attempts = 1,
                    LockedByWorkerName = "PruebaVigencia", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
                };
                queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, source.Id,
                    new Dictionary<long, PolicyAccessReconciliationScope> { [people[0].Id] = scope }).Write("{\"approved\":true}");
                db.Add(queue);
                await db.SaveChangesAsync();
                await using var runtime = CreateReconciliationRuntime(services, queue.Id, queue.LockedByWorkerName);
                var context = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!,
                    QueuePayload.Parse(payload), runtime);
                var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
                Assert.Equal(1, result.GetProperty("reconciledPersons").GetInt32());
                Assert.Equal(0, result.GetProperty("failed").GetInt32());

                db.ChangeTracker.Clear();
                var stored = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(stored.ResultJson)!;
                Assert.Equal(stored.EntityType, checkpoint.EntityType);
                Assert.Equal(stored.EntityId, checkpoint.EntityId);
                Assert.Equal(people[0].Id, Assert.Single(checkpoint.PersonScopes).Key);
                Assert.Equal(new[] { permissions[0].Id }, checkpoint.PersonScopes[people[0].Id].TechnicalPermissionIds);
                Assert.Empty(checkpoint.PersonScopes[people[0].Id].GrantTechnicalPermissionIds!);
                Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == queue.Id && x.EntityId == people[1].Id));

                // El payload cambia entre intentos; no reemplaza la población ni los destinos congelados.
                stored.Attempts = 2;
                stored.ProgressCurrent = 0;
                stored.PayloadJson = JsonSerializer.Serialize(new
                {
                    entityType = eventType, entityId = source.Id, sourceType = source.Type,
                    personIds = new[] { people[1].Id }, affectedTechnicalPermissionIds = new[] { permissions[1].PublicId },
                    execute = true, dryRun = false
                });
                await db.SaveChangesAsync();
                var retry = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(stored.Id))!,
                    QueuePayload.Parse(stored.PayloadJson), runtime);
                var retryResult = JsonSerializer.SerializeToElement(await handler.HandleAsync(retry, default));
                Assert.Equal(1, retryResult.GetProperty("reconciledPersons").GetInt32());
                Assert.Equal(0, retryResult.GetProperty("failed").GetInt32());
                db.ChangeTracker.Clear();
                var retriedCheckpoint = PolicyAccessReconciliationCheckpoint.Read(
                    (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id)).ResultJson)!;
                Assert.Equal(people[0].Id, Assert.Single(retriedCheckpoint.PersonScopes).Key);
                Assert.Equal(new[] { permissions[0].Id }, retriedCheckpoint.PersonScopes[people[0].Id].TechnicalPermissionIds);

                var invalid = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                invalid.ResultJson = new PolicyAccessReconciliationCheckpoint("OtraCausa", source.Id,
                    checkpoint.PersonScopes).Write(invalid.ResultJson);
                await db.SaveChangesAsync();
                var invalidContext = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(invalid.Id))!,
                    QueuePayload.Parse(invalid.PayloadJson), runtime);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(invalidContext, default));
                Assert.Contains("no corresponde", error.Message, StringComparison.Ordinal);
                db.ChangeTracker.Clear();

                invalid = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                invalid.ResultJson = checkpoint.Write(invalid.ResultJson);
                invalid.PayloadJson = JsonSerializer.Serialize(new
                {
                    entityType = eventType, entityId = source.Id + 1, sourceType = source.Type,
                    personIds = new[] { people[0].Id }, execute = true, dryRun = false
                });
                await db.SaveChangesAsync();
                var wrongIdContext = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(invalid.Id))!,
                    QueuePayload.Parse(invalid.PayloadJson), runtime);
                var wrongId = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(wrongIdContext, default));
                Assert.Contains("no corresponde", wrongId.Message, StringComparison.Ordinal);
                db.ChangeTracker.Clear();

                foreach (var invalidPayload in new[]
                {
                    JsonSerializer.Serialize(new { entityType = "TechnicalPermission", entityId = source.Id, sourceType = source.Type }),
                    JsonSerializer.Serialize(new { entityType = eventType, entityId = source.Id, sourceType = "OtraFuente" })
                })
                {
                    invalid = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                    invalid.PayloadJson = invalidPayload;
                    await db.SaveChangesAsync();
                    var wrongCauseContext = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(invalid.Id))!,
                        QueuePayload.Parse(invalidPayload), runtime);
                    var wrongCause = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(wrongCauseContext, default));
                    Assert.Contains("no corresponde", wrongCause.Message, StringComparison.Ordinal);
                    db.ChangeTracker.Clear();
                }

                invalid = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                invalid.PayloadJson = payload;
                invalid.ResultJson = "{\"approved\":true}";
                await db.SaveChangesAsync();
                var missingScopeContext = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(invalid.Id))!,
                    QueuePayload.Parse(payload), runtime);
                var missingScope = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(missingScopeContext, default));
                Assert.Contains("no conserva su alcance", missingScope.Message, StringComparison.Ordinal);
                db.ChangeTracker.Clear();
            }
            await using var verification = new SataxisDbContext(options);
            Assert.Equal(taskIds, await verification.AccessRemediationTasks.Select(x => x.Id).OrderBy(x => x).ToArrayAsync());
            Assert.Equal(originCount, await verification.Set<AccessRemediationTaskOrigin>().CountAsync());
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba Agile.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
