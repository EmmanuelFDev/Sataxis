using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AccountOwnershipReconciliationSelectsOnlyChangedAccountDespiteFullReconciliationSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Alcance de titularidad sin ejecutar Conectores externos");
            var db = fixture.Db;
            await ConfigureAutomaticExistingAccountLinkingAsync(db);
            var oldOwner = await db.Persons.AsNoTracking().FirstAsync(x => !x.IsDeleted);
            var newOwner = new Person { EmployeeNumber = "OWNERSHIP-SCOPE", FirstName = "Nuevo", LastName = "Titular", EmploymentStatus = "Active" };
            var laborRole = new LaborRole { Code = "OWNERSHIP-SCOPE", Name = "Acceso de dos conexiones", Status = "Active" };
            db.AddRange(newOwner, laborRole);
            await db.SaveChangesAsync();
            var available = await (from permission in db.TechnicalPermissions.AsNoTracking()
                join connector in db.Connectors.AsNoTracking() on permission.ConnectorId equals connector.Id
                where !permission.IsDeleted && permission.Status == "Active" && !connector.IsDeleted
                select new { permission.Id, permission.ConnectorId, connector.TechnicalConnectionId, connector.TechnicalConnection.TechnicalPlatformId }).ToArrayAsync();
            var targets = available.GroupBy(x => x.TechnicalConnectionId).Select(x => x.First()).Take(2).ToArray();
            Assert.Equal(2, targets.Length);
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = newOwner.Id, LaborRoleId = laborRole.Id });
            foreach (var target in targets)
                db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = target.Id });
            var changed = new Account { PersonId = oldOwner.Id, Username = "OWNERSHIP-CHANGED", TechnicalPlatformId = targets[0].TechnicalPlatformId, Status = "Active" };
            var unrelated = new Account { PersonId = newOwner.Id, Username = "OWNERSHIP-OTHER", TechnicalPlatformId = targets[1].TechnicalPlatformId, Status = "Active" };
            db.AddRange(changed, unrelated);
            await db.SaveChangesAsync();
            db.AddRange(new AccountTechnicalConnection { AccountId = changed.Id, ConnectorId = targets[0].ConnectorId, TechnicalConnectionId = targets[0].TechnicalConnectionId },
                new AccountTechnicalConnection { AccountId = unrelated.Id, ConnectorId = targets[1].ConnectorId, TechnicalConnectionId = targets[1].TechnicalConnectionId });
            db.SystemParameters.Add(Parameter("AccessModelChange.ReconcileAllAccessForAffectedPersons", "true"));
            await db.SaveChangesAsync();
            var actor = new TestCurrentSysUserService { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync() };
            var identity = new AccountIdentityApplicationService(db, new NullAuditWriter(), new AccessChangeTaskApplicationService(db, actor));
            Assert.Equal(OperationStatus.Success, (await identity.LinkPersonAsync(changed.PublicId, newOwner.PublicId,
                operationReason: "Corregir la titularidad de la Cuenta observada")).Status);
            Assert.Equal(oldOwner.Id, await db.Accounts.Where(x => x.Id == changed.Id).Select(x => x.PersonId).SingleAsync());
            var cause = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Account" && x.EntityId == changed.Id);
            var scopeService = new PolicyAccessReconciliationScopeService(db);
            var previousScope = await scopeService.ForAccountOwnershipChangeAsync(
                oldOwner.Id, changed.Id, cause.PayloadJson, default, requireAppliedOwnership: false);
            Assert.Empty(previousScope.TechnicalPermissionIds);
            var currentScope = await scopeService.ForAccountOwnershipChangeAsync(
                newOwner.Id, changed.Id, cause.PayloadJson, default, requireAppliedOwnership: false);
            Assert.Equal(new[] { changed.Id }, currentScope.AccountIds);
            Assert.True(currentScope.ReconcileAccountSelection);
            Assert.Equal(new[] { targets[0].Id }, currentScope.TechnicalPermissionIds);
            using (var payload = JsonDocument.Parse(cause.PayloadJson))
            {
                cause.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                Assert.Equal(OperationStatus.Success, (await identity.ApplyPersonChangeByInternalIdAsync(
                    changed.Id,
                    payload.RootElement.GetProperty("afterJson").GetString()!,
                    cause.Id)).Status);
            }
            db.ChangeTracker.Clear();
            Assert.Equal(newOwner.Id, await db.Accounts.Where(x => x.Id == changed.Id).Select(x => x.PersonId).SingleAsync());
            var calculation = new EffectiveAccessCalculationService(db);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), new NullAuditWriter());
            var impact = new AccessImpactService(db, new NullAuditWriter(), calculation, new PassThroughSecretProtector(), recipients);
            var existingTasks = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            var previous = await impact.ReconcilePersonAccessByInternalIdAsync(oldOwner.Id,
                new AccessImpactRequest(Reason: "Titularidad anterior", InternalOriginExecutionQueueItemId: cause.Id));
            Assert.Equal("NoAffectedTargets", previous!.Reconciliation!.Outcome);
            var current = await impact.ReconcilePersonAccessByInternalIdAsync(newOwner.Id,
                new AccessImpactRequest(Reason: "Titularidad posterior", InternalOriginExecutionQueueItemId: cause.Id));
            Assert.True(current!.Reconciliation!.GeneratedTasks > 0, current.Reconciliation.Message);
            db.ChangeTracker.Clear();
            var newTasks = await db.AccessRemediationTasks.Where(x => !existingTasks.Contains(x.Id)).ToArrayAsync();
            Assert.NotEmpty(newTasks);
            Assert.All(newTasks, x => Assert.Equal(changed.Id, x.AccountId));
            Assert.All(newTasks.Where(x => x.TechnicalPermissionId.HasValue), x => Assert.Equal(targets[0].Id, x.TechnicalPermissionId));
            Assert.All(await db.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == newOwner.Id).ToArrayAsync(),
                x => Assert.Equal(changed.Id, db.AccountTechnicalConnections.Single(y => y.Id == x.AccountTechnicalConnectionId).AccountId));
            var persisted = await db.Accounts.SingleAsync(x => x.Id == changed.Id);
            persisted.PersonId = oldOwner.Id;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => impact.ReconcilePersonAccessByInternalIdAsync(newOwner.Id,
                new AccessImpactRequest(Reason: "Detectar cambio posterior de titularidad", InternalOriginExecutionQueueItemId: cause.Id)));
            Assert.Equal(newTasks.Length, await db.AccessRemediationTasks.CountAsync(x => !existingTasks.Contains(x.Id)));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AccountOwnershipKeepsRecipientAuthorityAndRegistersBothPersonsAtomically()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Titularidad de Cuentas sin consultas externas");
            var db = fixture.Db;
            var people = await db.Persons.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Id).Take(2).ToArrayAsync();
            var admin = await db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserPublicId = admin.PublicId };
            var applicationConnector = await db.BusinessApplicationConnectors.AsNoTracking().Where(x => !x.IsDeleted)
                .Select(x => new { x.Id, x.ConnectorId, x.Connector.TechnicalConnectionId, x.Connector.TechnicalConnection.TechnicalPlatformId }).FirstAsync();
            var account = new Account { PersonId = people[0].Id, TechnicalPlatformId = applicationConnector.TechnicalPlatformId, Username = "propietario-sin-receptores" };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            await using (var failingDb = CreateTriggerFailureDatabase(db))
            {
                var failing = new AccountIdentityApplicationService(failingDb, new NullAuditWriter(),
                    new AccessChangeTaskApplicationService(failingDb, actor));
                await Assert.ThrowsAsync<InvalidOperationException>(() => failing.LinkPersonAsync(account.PublicId, people[1].PublicId,
                    operationReason: "Corregir la titularidad de la Cuenta observada"));
            }
            db.ChangeTracker.Clear();
            Assert.Equal(people[0].Id, await db.Accounts.Where(x => x.Id == account.Id).Select(x => x.PersonId).SingleAsync());
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == "Account" && x.EntityId == account.Id));
            var executionQueue = new ExecutionQueueService(db);
            var service = new AccountIdentityApplicationService(
                db,
                new NullAuditWriter(),
                new AccessChangeTaskApplicationService(db, actor, executionQueue: executionQueue));
            var options = new DbContextOptionsBuilder<SATAxis.Infrastructure.Data.SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SATAxis.Infrastructure.Data.SataxisDbContext.DefaultSchema)).Options;
            await using var runtimeServices = CreateReconciliationRuntimeServices(options);
            var handler = new AccessImpactQueueJobHandler(
                null!,
                new AccessImpactPopulationQuery(db),
                null!,
                null!,
                null!,
                null!,
                null!,
                executionQueue: executionQueue,
                accountIdentity: service);
            var moved = await service.LinkPersonAsync(account.PublicId, people[1].PublicId,
                operationReason: "Corregir la titularidad de la Cuenta observada");
            Assert.Equal(OperationStatus.Success, moved.Status);
            db.ChangeTracker.Clear();
            Assert.Equal(people[0].Id, await db.Accounts.Where(x => x.Id == account.Id).Select(x => x.PersonId).SingleAsync());
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Account" && x.EntityId == account.Id);
            using var payload = JsonDocument.Parse(queue.PayloadJson);
            Assert.Equal(people.Select(x => x.Id).Order(), payload.RootElement.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()));
            Assert.Equal(ExecutionQueueTypes.AccessModelReconciliation, queue.JobType);
            Assert.Equal(OperationStatus.Success, (await service.LinkPersonAsync(account.PublicId, people[1].PublicId,
                operationReason: "Corregir la titularidad de la Cuenta observada")).Status);
            Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == "Account" && x.EntityId == account.Id));
            Assert.Equal(OperationStatus.Conflict, (await service.UnlinkPersonAsync(account.PublicId,
                operationReason: "Retirar la titularidad de la Cuenta")).Status);
            queue.Status = ExecutionQueueStatuses.Running;
            queue.LockedByWorkerName = "account-ownership-worker";
            queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await using (var runtime = CreateReconciliationRuntime(runtimeServices, queue.Id, queue.LockedByWorkerName))
            {
                var context = new ExecutionQueueJobContext(
                    (await executionQueue.GetByInternalIdAsync(queue.Id))!,
                    QueuePayload.Parse(queue.PayloadJson),
                    runtime);
                await handler.HandleAsync(context, default);
            }
            db.ChangeTracker.Clear();
            Assert.Equal(people[1].Id, await db.Accounts.Where(x => x.Id == account.Id).Select(x => x.PersonId).SingleAsync());
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            queue.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            Assert.Equal(OperationStatus.Success, (await service.UnlinkPersonAsync(account.PublicId,
                operationReason: "Retirar la titularidad de la Cuenta")).Status);
            db.ChangeTracker.Clear();
            Assert.Equal(people[1].Id, await db.Accounts.Where(x => x.Id == account.Id).Select(x => x.PersonId).SingleAsync());
            var unlink = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Account"
                && x.EntityId == account.Id && x.Id != queue.Id);
            unlink.Status = ExecutionQueueStatuses.Running;
            unlink.LockedByWorkerName = "account-unlink-worker";
            unlink.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await using (var runtime = CreateReconciliationRuntime(runtimeServices, unlink.Id, unlink.LockedByWorkerName))
            {
                var context = new ExecutionQueueJobContext(
                    (await executionQueue.GetByInternalIdAsync(unlink.Id))!,
                    QueuePayload.Parse(unlink.PayloadJson),
                    runtime);
                await handler.HandleAsync(context, default);
            }
            db.ChangeTracker.Clear();
            Assert.Null(await db.Accounts.Where(x => x.Id == account.Id).Select(x => x.PersonId).SingleAsync());

            var boundOwner = new Person { EmployeeNumber = "OWNERSHIP-HISTORY", FirstName = "Titular", LastName = "Con historial", EmploymentStatus = "Active" };
            db.Persons.Add(boundOwner);
            await db.SaveChangesAsync();
            var bound = new Account { PersonId = boundOwner.Id, TechnicalPlatformId = applicationConnector.TechnicalPlatformId, Username = "propietario-con-historia" };
            db.Accounts.Add(bound);
            await db.SaveChangesAsync();
            var connection = new AccountTechnicalConnection { AccountId = bound.Id, ConnectorId = applicationConnector.ConnectorId, TechnicalConnectionId = applicationConnector.TechnicalConnectionId };
            db.AccountTechnicalConnections.Add(connection);
            await db.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = boundOwner.Id,
                AccountTechnicalConnectionId = connection.Id, BusinessApplicationConnectorId = applicationConnector.Id };
            db.ApplicationConnectorAccountRecipients.Add(recipient);
            await db.SaveChangesAsync();
            foreach (var deleted in new[] { false, true })
            {
                recipient.IsDeleted = deleted;
                recipient.DeletedAt = deleted ? DateTimeOffset.UtcNow : null;
                await db.SaveChangesAsync();
                Assert.Equal(OperationStatus.Conflict, (await service.LinkPersonAsync(bound.PublicId, people[1].PublicId,
                    operationReason: "Corregir la titularidad de la Cuenta observada")).Status);
                Assert.Equal(OperationStatus.Conflict, (await service.UnlinkPersonAsync(bound.PublicId,
                    operationReason: "Retirar la titularidad de la Cuenta")).Status);
                Assert.Equal(boundOwner.Id, await db.Accounts.Where(x => x.Id == bound.Id).Select(x => x.PersonId).SingleAsync());
            }
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == "Account" && x.EntityId == bound.Id));
        });
}
