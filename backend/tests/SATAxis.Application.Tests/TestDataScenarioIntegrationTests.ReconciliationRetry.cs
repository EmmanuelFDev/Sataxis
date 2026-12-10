using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task AgilePopulationRemovalRetryKeepsOriginalPhysicalScopeSql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Prueba SQL del reintento poblacional acotado");
            var db = fixture.Db;
            var account = await db.Accounts.SingleAsync(x => x.Username == "macosta_pr1" && x.Source == "Active Directory");
            var personId = account.PersonId!.Value;
            var permission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - TRNN_PTCAJE");
            await EnsureScenarioRecipientAsync(db, account.Id, permission.Id);
            var connector = await db.Connectors.SingleAsync(x => x.Id == permission.ConnectorId);
            var connectionEntity = await db.TechnicalConnections.SingleAsync(x => x.Id == connector.TechnicalConnectionId);
            connectionEntity.Type = TechnicalConnectionTypes.ActiveDirectoryLdap;
            connector.SupportsRemediation = true;
            connector.ReadOnlyMode = false;
            db.SystemParameters.Add(Parameter(WorkerDispatchParameterKeys.TechnicalAccessChange, WorkerDispatchModes.Manual));
            await db.SaveChangesAsync();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            var failingRecipients = new ApplicationConnectorAccountRecipientAccessService(db, new FailingScopeCalculation(),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            var admin = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserId = admin.Id, SysUserPublicId = admin.PublicId };
            var modelTasks = new AccessChangeTaskApplicationService(db, actor, audit: new NullAuditWriter());
            var agile = new AgileEnterpriseService(db, modelTasks, new NullAuditWriter(), actor);
            await using var services = CreateReconciliationRuntimeServices(options);

            foreach (var entityType in new[] { "AgileRole", "AgileTribe", "AgileSquad", "AgileChapter", "AgileGuild", "AgileStructureRoleConfiguration" })
            {
                db.ChangeTracker.Clear();
                var role = new AgileRole { Code = "RETRY-" + entityType, Name = "Rol de reintento", Status = "Activo" };
                var tribe = new AgileTribe { Code = "RETRY-" + entityType, Name = "Tribu de reintento", Status = "Activo" };
                var chapter = new AgileChapter { Code = "RETRY-" + entityType, Name = "Chapter de reintento", Status = "Activo" };
                var guild = new AgileGuild { Code = "RETRY-" + entityType, Name = "Guild de reintento", Status = "Activo" };
                db.AddRange(role, tribe, chapter, guild);
                await db.SaveChangesAsync();
                var squad = new AgileSquad { Code = "RETRY-" + entityType, Name = "Squad de reintento", TribeId = tribe.Id, Status = "Activo" };
                if (entityType != "AgileTribe") db.Add(squad);
                await db.SaveChangesAsync();
                // Una Tribu con Squads vigentes no admite eliminación: aquí se prueba su asignación directa.
                var structureType = entityType == "AgileTribe" ? "Tribe" : entityType == "AgileSquad" ? "Squad"
                    : entityType == "AgileGuild" ? "Guild" : "Chapter";
                var config = new AgileStructureRoleConfiguration
                {
                    StructureType = structureType, AgileRoleId = role.Id, Status = "Activo",
                    TribeId = structureType == "Tribe" ? tribe.Id : null,
                    SquadId = structureType == "Squad" ? squad.Id : null,
                    ChapterId = structureType == "Chapter" ? chapter.Id : null,
                    GuildId = structureType == "Guild" ? guild.Id : null
                };
                var assignment = new PersonAgileRoleAssignment
                {
                    PersonId = personId, AgileRoleId = role.Id, StructureType = structureType,
                    TribeId = config.TribeId, SquadId = config.SquadId, ChapterId = config.ChapterId, GuildId = config.GuildId,
                    Status = "Activo", AssignmentMode = "Permanente"
                };
                db.AddRange(config, assignment);
                await db.SaveChangesAsync();
                db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission
                {
                    AgileStructureRoleConfigurationId = config.Id, TechnicalPermissionId = permission.Id
                });
                await db.SaveChangesAsync();
                await recipients.SynchronizePolicyAccountsByInternalIdAsync(personId, "Preparación acotada del reintento",
                    reconciliationScope: new([], [], [permission.Id]));
                var entityId = entityType switch
                {
                    "AgileRole" => role.Id, "AgileTribe" => tribe.Id, "AgileSquad" => squad.Id,
                    "AgileChapter" => chapter.Id, "AgileGuild" => guild.Id, _ => config.Id
                };
                const string reason = "Retirar la fuente Agile y comprobar el reintento acotado";
                if (entityType == nameof(AgileRole))
                    await agile.DeleteRoleModelAsync(role.PublicId, reason);
                else if (entityType == nameof(AgileStructureRoleConfiguration))
                {
                    var current = await db.AgileStructureRoleConfigurations.AsNoTracking().SingleAsync(x => x.Id == config.Id);
                    await agile.RemoveStructureRoleConfigurationAsync(config.PublicId, reason,
                        rowVersion: Convert.ToBase64String(current.RowVersion));
                }
                else
                {
                    var publicId = entityType switch
                    {
                        nameof(AgileTribe) => tribe.PublicId, nameof(AgileSquad) => squad.PublicId,
                        nameof(AgileChapter) => chapter.PublicId, _ => guild.PublicId
                    };
                    await agile.DeleteStructureAsync(entityType["Agile".Length..], publicId, reason);
                }
                db.ChangeTracker.Clear();
                var queue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == entityType && x.EntityId == entityId
                    && (x.JobType == ExecutionQueueTypes.AgileRoleModelApplication || x.JobType == ExecutionQueueTypes.AgileStructureModelApplication));
                var payload = queue.PayloadJson;
                Assert.Equal(new[] { permission.Id }, PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)!
                    .PersonScopes[personId].TechnicalPermissionIds);
                queue.Status = ExecutionQueueStatuses.Running;
                queue.Attempts = 1;
                queue.LockedByWorkerName = "PruebaReintento";
                queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                await db.SaveChangesAsync();
                var queueService = new ExecutionQueueService(db);
                await using var runtime = CreateReconciliationRuntime(services, queue.Id, queue.LockedByWorkerName);
                var failingImpact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                    new PassThroughSecretProtector(), failingRecipients);
                var failingHandler = new AccessImpactQueueJobHandler(failingImpact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!);
                var firstContext = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(queue.Id))!,
                    QueuePayload.Parse(payload), runtime);
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => failingHandler.HandleAsync(firstContext, default));
                Assert.Equal("Fallo controlado de reconciliación para comprobar rollback SQL.", failure.GetBaseException().Message);
                db.ChangeTracker.Clear();
                var storedQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(storedQueue.ResultJson)!;
                Assert.Equal(new[] { personId }, checkpoint.PersonScopes.Keys);
                Assert.Equal(new[] { permission.Id }, checkpoint.PersonScopes[personId].TechnicalPermissionIds);
                Assert.Empty(checkpoint.PersonScopes[personId].RequestedTechnicalRoleIds);
                Assert.True((await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == assignment.Id)).IsDeleted);
                Assert.Equal(payload, storedQueue.PayloadJson);
                var persistedCheckpoint = JsonSerializer.Serialize(checkpoint);
                storedQueue.Attempts = 2;
                await db.SaveChangesAsync();
                var existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
                var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                    new PassThroughSecretProtector(), recipients);
                var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!);
                var context = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(queue.Id))!,
                    QueuePayload.Parse(payload), runtime);
                var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
                Assert.Equal(1, result.GetProperty("applied").GetInt32());
                Assert.Equal(0, result.GetProperty("failed").GetInt32());
                db.ChangeTracker.Clear();
                Assert.Equal(persistedCheckpoint, JsonSerializer.Serialize(PolicyAccessReconciliationCheckpoint.Read(
                    (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id)).ResultJson)));
                var tasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToArrayAsync();
                Assert.NotEmpty(tasks);
                Assert.All(tasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                    x => { Assert.Equal(permission.Id, x.TechnicalPermissionId); Assert.Null(x.TechnicalRoleId); });
                Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(x => x.AccountId == account.Id
                    && x.TechnicalPermissionId == permission.Id && x.ObservedState == "Present"));
                storedQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                storedQueue.Status = ExecutionQueueStatuses.Completed;
                storedQueue.FinishedAt = DateTimeOffset.UtcNow;
                storedQueue.LockedByWorkerName = string.Empty;
                storedQueue.LockedUntil = null;
                await db.SaveChangesAsync();
            }
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

}
