using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("SqlEntitlementTable", "Cancelled")]
    [InlineData("SqlDatabaseRole", "Failed")]
    [InlineData("SqlEntitlementTable", "PendingAccountResolution")]
    [InlineData("SqlDatabaseRole", "PendingAccountResolution")]
    [InlineData("SqlEntitlementTable", "PendingWithEffects")]
    [InlineData("SqlEntitlementTable", "PendingWithIdentityEffects")]
    [InlineData("SqlEntitlementTable", "PendingObserved")]
    [InlineData("SqlEntitlementTable", "PendingHistoricalTask")]
    [InlineData("SqlEntitlementTable", "CompletedNeedsAttention")]
    [InlineData("SqlEntitlementTable", "Scheduled")]
    [InlineData("SqlDatabaseRole", "Scheduled")]
    [InlineData("SqlEntitlementTable", "Observed")]
    [InlineData("SqlEntitlementTable", "UnknownObservation")]
    [InlineData("SqlEntitlementTable", "RetiredRecipient")]
    [InlineData("SqlEntitlementTable", "HistoricalTask")]
    [InlineData("SqlEntitlementTable", "HistoricalTaskWithoutAccount")]
    [InlineData("SqlEntitlementTable", "HistoricalObservationAfterOwnerChange")]
    [InlineData("SqlEntitlementTable", "ActiveSource")]
    [InlineData("SqlEntitlementTable", "MissingCheckpoint")]
    [InlineData("SqlEntitlementTable", "DifferentMovement")]
    [InlineData("SqlEntitlementTable", "ChangedDestination")]
    [InlineData("SqlEntitlementTable", "PendingResolutionJob")]
    [InlineData("SqlEntitlementTable", "DispatchedEffects")]
    public async Task ReturnAfterUndispatchedSqlGrantRequiresCausalProofAndNeverInventsARecipient(string mechanismKind, string scenario)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, directTarget: true);
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "VUELTA-SQL", Name = "SQL de la vuelta" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "VUELTA-SQL", Name = "SQL sin conexión física",
            Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id,
            ConfigurationJson = """{"connectionString":"Server=inaccesible.invalid;Database=Prueba;Integrated Security=True;Connect Timeout=1"}""" };
        db.Add(connection); await db.SaveChangesAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Acceso SQL",
            Kind = mechanismKind, Table = "AccesosPrueba192", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        var connector = new Connector { Code = "VUELTA-SQL", Name = "SQL del puesto anterior", TechnicalConnectionId = connection.Id,
            SupportsRemediation = true, ReadOnlyMode = false,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        var otherConnector = new Connector { Code = "OTRO-SQL-VUELTA", Name = "Otro Conector", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, otherConnector); await db.SaveChangesAsync();
        var relation = new BusinessApplicationConnector { BusinessApplicationId = seed.TargetRelation.BusinessApplicationId, ConnectorId = connector.Id };
        db.Add(relation);
        var permission = await db.TechnicalPermissions.SingleAsync(row => row.Id == seed.TargetPermission.Id);
        permission.ConnectorId = connector.Id; permission.Action = mechanismKind; permission.AccessMechanismId = mechanism.Id;
        var resource = await db.TechnicalAccessResources.SingleAsync(row => row.Id == permission.TechnicalAccessResourceId);
        resource.TechnicalConnectionId = connection.Id; resource.ResourceType = TechnicalAccessResourceTypes.DefaultForAction(mechanismKind);
        resource.ExternalReferenceType = mechanismKind; resource.ExternalReference = "ACCESO_NO_DESPACHADO";
        await db.SaveChangesAsync();
        var identity = await AddRecipientCandidateAsync(db, seed.Person.Id, platform.Id, connector.Id, connection.Id, "sql_ya_existente");
        var other = await AddRecipientCandidateAsync(db, seed.Person.Id, platform.Id, otherConnector.Id, connection.Id, "otro_sql");
        var source = await db.PersonOrganizationalAssignments.SingleAsync(row => row.Id == seed.Source.Id);
        var target = await db.PersonOrganizationalAssignments.SingleAsync(row => row.Id == seed.Target.Id);
        var movement = new PersonOrganizationalMovement { PersonId = seed.Person.Id, SourceAssignmentId = source.Id,
            TargetAssignmentId = target.Id, PreparationQueueItemId = seed.OriginId, RequestedStartAt = target.ValidFrom,
            Reason = "Ida fallida de la regresión" };
        db.Add(movement); await db.SaveChangesAsync();
        var forward = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Move, EntityType = nameof(PersonOrganizationalAssignment), EntityId = target.Id,
            ParentExecutionQueueItemId = seed.OriginId, RequestSource = FormalLogicalAccountCause.FormalLifecycleSource,
            Status = ExecutionQueueStatuses.Completed, PayloadJson = JsonSerializer.Serialize(new { movementId = movement.Id, isReturn = false }) };
        db.Add(forward); await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(forward, seed.Person.Id, target.Id, source.Id, default);
        var forwardFrozen = forward.ResultJson;
        // Reproduce el estado persistido por la versión anterior: bloqueo previo al despacho, luego fallo/cancelación.
        var failed = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = forward.Id,
            Status = scenario == "ActiveSource" ? ExecutionQueueStatuses.Running
                : scenario.StartsWith("Pending", StringComparison.Ordinal) || scenario == "CompletedNeedsAttention" ? ExecutionQueueStatuses.Completed
                : scenario == "Failed" ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Cancelled,
            ResultJson = JsonSerializer.Serialize(new { reconciliation = new {
                Outcome = scenario.StartsWith("Pending", StringComparison.Ordinal) ? "PendingAccountResolution" : "NeedsAttention",
                GeneratedTasks = scenario is "DispatchedEffects" or "PendingWithEffects" ? 1 : 0,
                GeneratedIdentityTasks = scenario == "PendingWithIdentityEffects" ? 1 : 0 } }) };
        db.Add(failed);
        var at = DateTimeOffset.UtcNow.AddSeconds(-1);
        target.ValidTo = at;
        var returned = new PersonOrganizationalAssignment { PersonId = seed.Person.Id, OrganizationUnitPositionId = source.OrganizationUnitPositionId,
            IsPrimary = true, ValidFrom = at, ContinuationOfAssignmentId = source.Id, AssignmentSource = "Manual" };
        db.Add(returned); await db.SaveChangesAsync();
        movement.ReturnAssignmentId = returned.Id;
        if (scenario == "Scheduled") movement.RequestedReturnAt = at;
        else movement.CompensatedAt = at;
        // Restaurar AD todavía requiere su Grant; no se fabrica evidencia SQL para hacerlo avanzar.
        var ad = await db.AccountTechnicalPermissionAssignments.SingleAsync(); ad.ObservedState = TechnicalAccessAssignmentStates.Absent;
        var reversal = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Move, EntityType = nameof(PersonOrganizationalAssignment), EntityId = returned.Id,
            RequestSource = FormalLogicalAccountCause.FormalLifecycleSource, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = JsonSerializer.Serialize(new { movementId = scenario == "DifferentMovement" ? movement.Id + 1000 : movement.Id,
                previousAssignmentId = target.Id, isReturn = true, logicalAccountDecisions = Array.Empty<AcceptedLogicalAccountDecision>() }) };
        db.Add(reversal); await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(reversal, seed.Person.Id, returned.Id, target.Id, default);
        var frozen = reversal.ResultJson;
        var scope = PolicyAccessReconciliationCheckpoint.Read(frozen)!.PersonScopes[seed.Person.Id];
        Assert.Equal(new[] { permission.Id }, scope.RemovedTechnicalPermissionIds);
        Assert.Equal(new[] { seed.SourcePermission.Id }, scope.GrantTechnicalPermissionIds);
        if (scenario is "Observed" or "UnknownObservation" or "PendingObserved")
            db.Add(new AccountTechnicalPermissionAssignment { AccountId = identity.AccountId, TechnicalPermissionId = permission.Id,
                DesiredState = TechnicalAccessAssignmentStates.Absent,
                ObservedState = scenario is "Observed" or "PendingObserved" ? TechnicalAccessAssignmentStates.Present : TechnicalAccessAssignmentStates.Unknown });
        if (scenario == "RetiredRecipient") db.Add(new ApplicationConnectorAccountRecipient { PersonId = seed.Person.Id,
            BusinessApplicationConnectorId = relation.Id, AccountTechnicalConnectionId = identity.Id, IsDeleted = true });
        if (scenario is "HistoricalTask" or "PendingHistoricalTask") db.Add(new AccessRemediationTask { PersonId = seed.Person.Id, AccountId = identity.AccountId,
            TechnicalPermissionId = permission.Id, ConnectorId = connector.Id, Status = AccessRemediationStatuses.Cancelled, IsDeleted = true });
        if (scenario == "HistoricalTaskWithoutAccount") db.Add(new AccessRemediationTask { PersonId = seed.Person.Id,
            TechnicalPermissionId = permission.Id, ConnectorId = connector.Id, Status = AccessRemediationStatuses.Cancelled, IsDeleted = true });
        if (scenario == "HistoricalObservationAfterOwnerChange")
        {
            var owner = new Person { EmployeeNumber = "OTRO-TITULAR", FirstName = "Otra", LastName = "Persona" };
            db.Add(owner); await db.SaveChangesAsync();
            (await db.Accounts.SingleAsync(row => row.Id == identity.AccountId)).PersonId = owner.Id;
            db.Add(new AccountTechnicalPermissionAssignment { AccountId = identity.AccountId, TechnicalPermissionId = permission.Id,
                DesiredState = TechnicalAccessAssignmentStates.Absent, ObservedState = TechnicalAccessAssignmentStates.Present });
        }
        if (scenario == "PendingResolutionJob") db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = target.Id, Status = ExecutionQueueStatuses.Queued });
        if (scenario == "MissingCheckpoint") forward.ResultJson = "{}";
        if (scenario == "ChangedDestination") resource.ExternalReference = "OTRO_RECURSO";
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = reversal.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation); await db.SaveChangesAsync();
        AccessDeviation? expiredIncident = null;
        if (scenario == "PendingAccountResolution")
        {
            expiredIncident = new AccessDeviation { PersonId = seed.Person.Id, BusinessApplicationId = relation.BusinessApplicationId,
                BusinessApplicationConnectorId = relation.Id, TechnicalPlatformId = platform.Id,
                DeviationType = AccessDeviationTypes.MissingRecipientAccount, Status = AccessDeviationStatuses.Open,
                DeviationNumber = "CUENTA-IDA-NO-DESPACHADA" };
            db.Add(expiredIncident); await db.SaveChangesAsync();
            Assert.True(await new FormalLogicalAccountCause(seed.Person.Id, target.Id, failed.Id, relation.Id, connector.Id, connection.Id,
                target.ValidFrom, [], [permission.Id], RequiresPackage: true).RegisterAsync(db, forward, expiredIncident, default));
            await db.SaveChangesAsync();
        }
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        if (scenario == "ChangedDestination")
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id,
                "Vuelta luego de la ida fallida", internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope));
            Assert.Contains("destino físico", exception.Message); return;
        }
        var result = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Vuelta luego de la ida fallida",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        var accepted = scenario is "Cancelled" or "Failed" or "Scheduled" or "PendingAccountResolution";
        Assert.Equal(accepted ? "TasksScheduled" : "NeedsAttention", result.Outcome);
        Assert.Equal("NotChecked", result.PhysicalCoverage);
        if (accepted)
        {
            if (expiredIncident is not null)
                Assert.Equal(AccessDeviationStatuses.Closed,
                    (await db.AccessDeviations.AsNoTracking().SingleAsync(row => row.Id == expiredIncident.Id)).Status);
            Assert.Contains("otorgamientos no despachados", result.Message);
            var task = Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.Equal(seed.Account.Id, task.AccountId); Assert.Equal(seed.SourcePermission.Id, task.TechnicalPermissionId);
            Assert.Equal("GovernedPermissionGrant", task.RemediationType);
            var executionScope = await new PolicyAccessReconciliationExecutionScopeService(db).ReadTaskScopeAsync(task, seed.Person.Id, default);
            Assert.NotNull(executionScope);
            Assert.DoesNotContain(permission.Id, executionScope.RemovedTechnicalPermissionIds ?? []);
            Assert.Contains(seed.SourcePermission.Id, executionScope.GrantTechnicalPermissionIds!);
            Assert.Empty(await new TechnicalRolePackagePreflightService(db).ValidateTaskAsync(task, true, default));
            var repeated = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Repetir vuelta",
                internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
            Assert.Equal(0, repeated.GeneratedTasks);
            if (scenario == "Cancelled")
            {
                // Una observación posterior invalida la excepción antes de ejecutar; nunca se declara ausencia.
                db.Add(new AccountTechnicalPermissionAssignment { AccountId = identity.AccountId, TechnicalPermissionId = permission.Id,
                    DesiredState = TechnicalAccessAssignmentStates.Absent, ObservedState = TechnicalAccessAssignmentStates.Unknown });
                await db.SaveChangesAsync();
                Assert.Contains(await new TechnicalRolePackagePreflightService(db).ValidateTaskAsync(task, true, default),
                    issue => issue.Contains("Cuenta receptora", StringComparison.Ordinal));
            }
        }
        else Assert.False(await db.AccessRemediationTasks.AnyAsync(task => !task.IsDeleted));
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(link => link.BusinessApplicationConnectorId == relation.Id));
        Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(row => row.AccountId == other.AccountId));
        Assert.Equal(3, await db.Accounts.CountAsync());
        Assert.Equal(frozen, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == reversal.Id)).ResultJson);
        if (scenario != "MissingCheckpoint") Assert.Equal(forwardFrozen, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == forward.Id)).ResultJson);
        var requirements = await db.ExecutionQueueItems.AsNoTracking()
            .Where(row => row.JobType == ExecutionQueueTypes.LogicalAccountRequirement).ToArrayAsync();
        if (expiredIncident is null) Assert.Empty(requirements);
        else
        {
            var original = Assert.Single(requirements);
            Assert.Equal(forward.Id, original.ParentExecutionQueueItemId);
            var closed = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.ParentExecutionQueueItemId == original.Id
                && row.RequestSource == FormalLogicalAccountCause.ContinuationSource);
            Assert.Equal(ExecutionQueueStatuses.Completed, closed.Status);
            Assert.False(PolicyAccessReconciliationCheckpoint.Read(closed.ResultJson)!.PersonScopes[seed.Person.Id].HasTechnicalTargets);
        }
    }
}
