using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileMetadataChangeDoesNotReconcileUnchangedIdentitiesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var tribePerson = new Person { EmployeeNumber = "PRUEBA-METADATO-TRIBE", FirstName = "Persona", LastName = "Tribe" };
            var squadPerson = new Person { EmployeeNumber = "PRUEBA-METADATO-SQUAD", FirstName = "Persona", LastName = "Squad" };
            var chapterPerson = new Person { EmployeeNumber = "PRUEBA-METADATO-CHAPTER", FirstName = "Persona", LastName = "Chapter" };
            var guildPerson = new Person { EmployeeNumber = "PRUEBA-METADATO-GUILD", FirstName = "Persona", LastName = "Guild" };
            var role = new AgileRole { Code = "PRUEBA-METADATO-AGILE", Name = "Rol de prueba", Status = "Activo" };
            var tribe = new AgileTribe { Code = "PRUEBA-METADATO-TRIBE", Name = "Tribe de prueba", Status = "Activo" };
            var squad = new AgileSquad { Code = "PRUEBA-METADATO-SQUAD", Name = "Squad de prueba", Status = "Activo" };
            var chapter = new AgileChapter { Code = "PRUEBA-METADATO-AGILE", Name = "Chapter de prueba", Status = "Activo" };
            var guild = new AgileGuild { Code = "PRUEBA-METADATO-GUILD", Name = "Guild de prueba", Status = "Activo" };
            db.AddRange(tribePerson, squadPerson, chapterPerson, guildPerson, role, tribe, chapter, guild);
            await db.SaveChangesAsync();
            squad.TribeId = tribe.Id;
            db.Add(squad);
            await db.SaveChangesAsync();
            db.AddRange(
                new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id, Status = "Activo" },
                new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id, Status = "Activo" },
                new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo" },
                new AgileStructureRoleConfiguration { StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id, Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = tribePerson.Id, AgileRoleId = role.Id, StructureType = "Tribe", TribeId = tribe.Id, Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = squadPerson.Id, AgileRoleId = role.Id, StructureType = "Squad", SquadId = squad.Id, Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = chapterPerson.Id, AgileRoleId = role.Id, StructureType = "Chapter", ChapterId = chapter.Id, Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = guildPerson.Id, AgileRoleId = role.Id, StructureType = "Guild", GuildId = guild.Id, Status = "Activo" });
            await db.SaveChangesAsync();
            foreach (var (entityType, entityId) in new[]
            {
                (nameof(AgileTribe), tribe.Id), (nameof(AgileSquad), squad.Id),
                (nameof(AgileChapter), chapter.Id), (nameof(AgileGuild), guild.Id),
                (nameof(AgileRole), role.Id)
            })
            {
                var before = entityType == nameof(AgileSquad)
                    ? JsonSerializer.Serialize(new { Status = "Activo", Objective = "Antes" })
                    : JsonSerializer.Serialize(new { Status = "Activo", Description = "Antes" });
                var after = entityType == nameof(AgileSquad)
                    ? JsonSerializer.Serialize(new { Status = "Activo", Objective = "Después" })
                    : JsonSerializer.Serialize(new { Status = "Activo", Description = "Después" });
                var task = new ExecutionQueueItem
                {
                    QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    EntityType = entityType, EntityId = entityId,
                    Status = ExecutionQueueStatuses.Running,
                    PayloadJson = JsonSerializer.Serialize(new { beforeJson = before })
                };
                db.Add(task);
                await db.SaveChangesAsync();

                await new AgileReconciliationCheckpointService(db)
                    .CaptureAsync(task.Id, entityType, entityId, after, default);
                db.ChangeTracker.Clear();

                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(await db.ExecutionQueueItems.AsNoTracking()
                    .Where(x => x.Id == task.Id).Select(x => x.ResultJson).SingleAsync());
                Assert.NotNull(checkpoint);
                Assert.True(checkpoint.PopulationResolved);
                Assert.Empty(checkpoint.PersonScopes);
            }
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileValidityAndAssignmentCheckpointsPreserveEffectiveChangesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Vigencias Agile acotadas, sin acceso externo");
            var db = fixture.Db;
            var permission = await db.TechnicalPermissions.AsNoTracking()
                .FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            var person = new Person { EmployeeNumber = "PRUEBA-VIGENCIA-AGILE", FirstName = "Persona", LastName = "Vigencia Agile" };
            var role = new AgileRole { Code = "PRUEBA-VIGENCIA-AGILE", Name = "Rol de vigencia", Status = "Activo" };
            var chapter = new AgileChapter { Code = "PRUEBA-VIGENCIA-AGILE", Name = "Chapter de vigencia", Status = "Activo" };
            var tribe = new AgileTribe { Code = "PRUEBA-VIGENCIA-AGILE", Name = "Tribu de vigencia", Status = "Activo" };
            db.AddRange(person, role, chapter, tribe);
            await db.SaveChangesAsync();
            var tribeConfiguration = new AgileStructureRoleConfiguration
            { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id, Status = "Activo" };
            var tribeAssignment = new PersonAgileRoleAssignment
            { PersonId = person.Id, StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id, Status = "Activo" };
            db.AddRange(tribeConfiguration, tribeAssignment);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleTechnicalPermission
            { AgileStructureRoleConfigurationId = tribeConfiguration.Id, TechnicalPermissionId = permission.Id });
            await db.SaveChangesAsync();
            var configuration = new AgileStructureRoleConfiguration
            { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo" };
            var assignment = new PersonAgileRoleAssignment
            { PersonId = person.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo" };
            db.AddRange(configuration, assignment);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleTechnicalPermission
            { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id });
            await db.SaveChangesAsync();
            var queueService = new ExecutionQueueService(db);
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService(), executionQueue: queueService);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), queueService, modelTasks: tasks);
            var today = DateTimeOffset.UtcNow.UtcDateTime.Date;
            foreach (var entity in new[] { (Type: "AgileRole", Id: role.Id), (Type: "AgileStructureRoleConfiguration", Id: configuration.Id),
                (Type: "AgileTribe", Id: tribe.Id) })
            foreach (var change in new[]
            {
                (Before: today.AddDays(2), After: today.AddDays(7), Grant: true, Revoke: false),
                (Before: today.AddDays(-1), After: today.AddDays(7), Grant: true, Revoke: false),
                (Before: today.AddDays(2), After: today.AddDays(-1), Grant: false, Revoke: true)
            })
            {
                string Snapshot(DateTime end) => entity.Type == "AgileTribe"
                    ? JsonSerializer.Serialize(new { Status = "Activo", StartDate = today.AddDays(-10), EndDate = end })
                    : JsonSerializer.Serialize(new { Status = "Activo", ValidTo = end, TechnicalPermissionIds = new[] { permission.Id } });
                var queue = new ExecutionQueueItem
                {
                    QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    EntityType = entity.Type, EntityId = entity.Id, Status = ExecutionQueueStatuses.Queued,
                    PayloadJson = JsonSerializer.Serialize(new { beforeJson = Snapshot(change.Before) })
                };
                db.Add(queue);
                await db.SaveChangesAsync();
                var queueId = queue.Id;
                await new AgileReconciliationCheckpointService(db)
                    .CaptureAsync(queueId, entity.Type, entity.Id, Snapshot(change.After), default, preparing: true);
                db.ChangeTracker.Clear();
                var scope = PolicyAccessReconciliationCheckpoint.Read(await db.ExecutionQueueItems.AsNoTracking()
                    .Where(x => x.Id == queueId).Select(x => x.ResultJson).SingleAsync())!.PersonScopes[person.Id];
                Assert.Equal(change.Grant ? new[] { permission.Id } : [], scope.GrantTechnicalPermissionIds!);
                Assert.Equal(change.Revoke ? new[] { permission.Id } : [], scope.RemovedTechnicalPermissionIds ?? []);
                Assert.Equal(change.Grant || change.Revoke ? new[] { permission.Id } : [], scope.TechnicalPermissionIds);
                var captured = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId);
                captured.Status = ExecutionQueueStatuses.Cancelled;
                await db.SaveChangesAsync();
            }

            var foreignPermission = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active" && x.Id != permission.Id);
            var inactiveChapter = new AgileChapter { Code = "PRUEBA-CONFIG-INACTIVA", Name = "Configuración inactiva", Status = "Activo" };
            db.Add(inactiveChapter);
            await db.SaveChangesAsync();
            var inactiveConfiguration = new AgileStructureRoleConfiguration
            { StructureType = "Chapter", ChapterId = inactiveChapter.Id, AgileRoleId = role.Id, Status = "Inactivo" };
            var unrelatedAssignment = new PersonAgileRoleAssignment
            { PersonId = person.Id, StructureType = "Chapter", ChapterId = inactiveChapter.Id, AgileRoleId = role.Id, Status = "Activo" };
            db.AddRange(inactiveConfiguration, unrelatedAssignment);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleTechnicalPermission
            { AgileStructureRoleConfigurationId = inactiveConfiguration.Id, TechnicalPermissionId = foreignPermission.Id });
            await db.SaveChangesAsync();
            foreach (var status in new[] { "Inactive", "Active" })
            {
                var stateQueue = new ExecutionQueueItem
                {
                    QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    EntityType = nameof(AgileRole), EntityId = role.Id, Status = ExecutionQueueStatuses.Queued,
                    PayloadJson = JsonSerializer.Serialize(new { beforeJson = JsonSerializer.Serialize(new { Status = status == "Active" ? "Inactive" : "Active" }) })
                };
                db.Add(stateQueue);
                await db.SaveChangesAsync();
                await new AgileReconciliationCheckpointService(db).CaptureAsync(stateQueue.Id,
                    nameof(AgileRole), role.Id, JsonSerializer.Serialize(new { Status = status }), default, preparing: true);
                db.ChangeTracker.Clear();
                var stateScope = PolicyAccessReconciliationCheckpoint.Read(await db.ExecutionQueueItems.Where(x => x.Id == stateQueue.Id)
                    .Select(x => x.ResultJson).SingleAsync())!.PersonScopes[person.Id];
                Assert.DoesNotContain(foreignPermission.Id, stateScope.TechnicalPermissionIds);
                Assert.Equal(new[] { permission.Id }, stateScope.TechnicalPermissionIds);
                Assert.Equal(status == "Active" ? new[] { permission.Id } : [], stateScope.GrantTechnicalPermissionIds!);
                Assert.Equal(status == "Inactive" ? new[] { permission.Id } : [], stateScope.RemovedTechnicalPermissionIds!);
                var captured = await db.ExecutionQueueItems.SingleAsync(x => x.Id == stateQueue.Id);
                captured.Status = ExecutionQueueStatuses.Cancelled;
                await db.SaveChangesAsync();
            }

            tribe = await db.AgileTribes.SingleAsync(x => x.Id == tribe.Id);
            tribe.EndDate = today.AddDays(3);
            await db.SaveChangesAsync();
            var expirations = new AgileExpirationService(db);
            await expirations.DiscoverDueAsync(DateTimeOffset.UtcNow);
            db.ChangeTracker.Clear();
            var expiration = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.EntityType.StartsWith("AgileExpiration:AgileTribe:") && x.EntityId == tribe.Id);
            var expirationJson = expiration.ResultJson;
            var expirationScope = PolicyAccessReconciliationCheckpoint.Read(expirationJson)!.PersonScopes[person.Id];
            Assert.Empty(expirationScope.GrantTechnicalPermissionIds!);
            Assert.Equal(new[] { permission.Id }, expirationScope.RemovedTechnicalPermissionIds);
            await expirations.DiscoverDueAsync(DateTimeOffset.UtcNow);
            db.ChangeTracker.Clear();
            Assert.Equal(expirationJson, await db.ExecutionQueueItems.Where(x => x.Id == expiration.Id)
                .Select(x => x.ResultJson).SingleAsync());

            assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id);
            assignment.Status = "Pendiente de aprobación";
            await db.SaveChangesAsync();
            await SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(db, ct =>
                AgileAssignmentLifecycleRegistration.PrepareAsync(db, tasks, assignment, false, "Prueba SQL aislada", ct),
                default, System.Data.IsolationLevel.Serializable);
            db.ChangeTracker.Clear();
            var assignmentQueue = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.EntityType == nameof(PersonAgileRoleAssignment)
                && x.EntityId == assignment.Id);
            var frozen = PolicyAccessReconciliationCheckpoint.Read(assignmentQueue.ResultJson)!.PersonScopes[person.Id];
            Assert.Equal(new[] { permission.Id }, frozen.GrantTechnicalPermissionIds);
            Assert.Empty(frozen.RemovedTechnicalPermissionIds ?? []);
            db.Remove(await db.AgileStructureRoleTechnicalPermissions.SingleAsync(x => x.AgileStructureRoleConfigurationId == configuration.Id));
            await db.SaveChangesAsync();
            var outcome = await new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients).ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new(Execute: true, DryRun: false, InternalOriginExecutionQueueItemId: assignmentQueue.Id));
            Assert.Equal(0, outcome!.Reconciliation!.GeneratedTasks);
            db.ChangeTracker.Clear();
            Assert.Equal(assignmentQueue.ResultJson, await db.ExecutionQueueItems.AsNoTracking()
                .Where(x => x.Id == assignmentQueue.Id).Select(x => x.ResultJson).SingleAsync());
            var taskCount = await db.AccessRemediationTasks.CountAsync();
            var recipientCount = await db.ApplicationConnectorAccountRecipients.CountAsync();
            var invalidOrigin = new ExecutionQueueItem
            {
                QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Running, PayloadJson = "{}"
            };
            db.Add(invalidOrigin);
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => recipients.ReconcilePolicyAccountsByInternalIdAsync(
                person.Id, "Origen sin alcance", internalOriginExecutionQueueItemId: invalidOrigin.Id));
            var unrelatedPermissionId = await db.TechnicalPermissions.Where(x => !x.IsDeleted && x.Id != permission.Id)
                .Select(x => x.Id).FirstAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => recipients.MaterializePolicyReconciliationScopeAsync(
                new([], [], [permission.Id], RemovedTechnicalPermissionIds: [unrelatedPermissionId])));
            db.ChangeTracker.Clear();
            Assert.Equal(taskCount, await db.AccessRemediationTasks.CountAsync());
            Assert.Equal(recipientCount, await db.ApplicationConnectorAccountRecipients.CountAsync());
        });
}
