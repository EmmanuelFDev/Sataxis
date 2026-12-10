using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Recuperar")]
    [InlineData("RevisionAnterior")]
    [InlineData("InmediataRevisionAnterior")]
    [InlineData("RevisionPosterior")]
    [InlineData("Rechazada")]
    [InlineData("Cancelada")]
    [InlineData("YaAplicada")]
    [InlineData("PoliticaExplicita")]
    [InlineData("FalloNuevo")]
    [InlineData("CausaVencida")]
    [InlineData("CandidataCambiada")]
    [InlineData("PoliticaCambiada")]
    [InlineData("CandidatasAmbiguas")]
    [InlineData("EsperaOtraPropuesta")]
    [InlineData("PaqueteSeguro")]
    [InlineData("ReservaDeCuenta")]
    [InlineData("ReintentoIncierto")]
    [InlineData("TrabajoActivo")]
    [InlineData("HistoriaEscritura")]
    [InlineData("EvidenciaPorTrabajo")]
    [InlineData("ResultadoAusente")]
    [InlineData("TipoDesconocido")]
    [InlineData("EscrituraVerificada")]
    [InlineData("NoDespachado")]
    public async Task SynchronizationRecoversOnlyItsUnappliedRecipientWithFreshApprovals(string scenario)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "solicita.recuperacion", Email = "solicita@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprueba.recuperacion", Email = "aprueba@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(requester, approver, role);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.Add(new ActionGovernancePolicy
        {
            Code = "RECUPERAR-RECEPTOR", Name = "Vinculación gobernada", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.UpdateConnectors, ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active"
        });
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        var pair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == seed.Target.OrganizationUnitPositionId);
        var previews = await new LogicalAccountRequirementPlanner(db).ForFormalAssignmentAsync(seed.Person.Id, at,
            new(pair.Id, null, source.Id), at, default);
        var preview = Assert.Single(previews);
        var accepted = await LogicalAccountDecisionValidation.AcceptAsync(db, requester.PublicId,
            [new(preview.ApplicationId, preview.ConnectorId, preview.IsReturn, preview.PreviewVersion,
                scenario.Contains("Revision", StringComparison.Ordinal) ? LogicalAccountDecisionMode.Reuse : LogicalAccountDecisionMode.Automatic,
                ExistingAccountId: scenario.Contains("Revision", StringComparison.Ordinal) ? seed.Account.PublicId : null)], previews, default);
        source.ValidTo = at;
        seed.Target.ValidFrom = at;
        db.Add(seed.Target);
        await db.SaveChangesAsync();
        var original = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Move,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = seed.Target.Id,
            RequestSource = FormalLogicalAccountCause.FormalLifecycleSource,
            Status = ExecutionQueueStatuses.Completed, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new { reason = "Traslado con receptor pendiente", logicalAccountDecisions = accepted })
        };
        db.Add(original); await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(original,
            seed.Person.Id, seed.Target.Id, source.Id, default);
        var scope = PolicyAccessReconciliationCheckpoint.Read(original.ResultJson)!.PersonScopes[seed.Person.Id];
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = original.Id,
            Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation); await db.SaveChangesAsync();
        var worker = new WorkerCurrentSysUserService();
        var queue = new ExecutionQueueService(db);
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), queue,
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: new LogicalContinuationActor(requester));
        var evaluated = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Evaluar necesidad de receptor",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.Equal("PendingAccountResolution", evaluated.Outcome);
        evaluation.Status = ExecutionQueueStatuses.Completed;
        var automation = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement);
        automation.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var pending = await model.ResolveLogicalAccountRequirementByInternalIdAsync(automation.Id);
        var old = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == pending.ApprovalTaskId);
        var oldWorkflow = await db.ApprovalWorkflows.SingleAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(old.PublicId,
            new("Aprobación anterior", oldWorkflow.PublicId))).Status);
        old.Status = scenario == "Rechazada" ? ExecutionQueueStatuses.Rejected
            : scenario == "Cancelada" ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Failed;
        old.ErrorMessage = "La propuesta anterior no pudo aplicarse.";
        automation.Status = ExecutionQueueStatuses.Completed;
        var person = await db.Persons.SingleAsync(x => x.Id == seed.Person.Id);
        person.LastName += " actualizado"; // La propuesta nueva debe capturar la versión actual.
        if (scenario == "YaAplicada")
            (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == old.Id)).AppliedAt = DateTimeOffset.UtcNow;
        if (scenario == "PoliticaExplicita")
            (await db.SystemParameters.SingleAsync(x => x.Key == LogicalAccountRecipientPolicy.ExistingLinkKey)).Value = LogicalAccountRecipientPolicy.DefaultExistingLink;
        if (scenario is "RevisionAnterior" or "InmediataRevisionAnterior")
            (await db.Accounts.SingleAsync(x => x.Id == seed.Account.Id)).IdentityRevision = Guid.NewGuid();
        if (scenario == "InmediataRevisionAnterior")
        {
            var immediatePolicy = await db.ActionGovernancePolicies.SingleAsync(x => x.Code == "RECUPERAR-RECEPTOR");
            immediatePolicy.ExecutionMode = ActionExecutionModes.Immediate;
            immediatePolicy.RequiredApprovalCount = 0;
            immediatePolicy.ApprovalLevels = [];
        }
        await db.SaveChangesAsync();
        var oldResult = old.ResultJson;
        var targets = await model.GetSynchronizationTargetsByInternalIdAsync(seed.Person.Id,
            new(AccountAccessSynchronizationSelection.ConnectorApplications, [seed.Account.PublicId]));
        if (scenario is "PaqueteSeguro" or "ReservaDeCuenta" or "ReintentoIncierto" or "TrabajoActivo"
            or "HistoriaEscritura" or "EvidenciaPorTrabajo" or "ResultadoAusente" or "TipoDesconocido" or "EscrituraVerificada" or "NoDespachado")
        {
            await VerifyHistoricalSynchronizationRecoveryAsync(db, model, seed, targets, requester, scenario);
            return;
        }
        var requested = await model.QueueAuthorizedSynchronizationByInternalIdAsync(seed.Person.Id, targets,
            AccountAccessSynchronizationSelection.ConnectorApplications, "Sincronizar y recuperar el receptor", null);
        var preparations = await db.ExecutionQueueItems.Where(x => x.RequestSource ==
            ApplicationConnectorAccountRecipientAccessService.SynchronizationAccountRecoverySource).ToArrayAsync();
        if (scenario is "Rechazada" or "Cancelada" or "YaAplicada" or "PoliticaExplicita")
        {
            Assert.Empty(preparations);
            Assert.Equal(1, await db.ApprovalWorkflows.CountAsync());
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
            return;
        }
        Assert.Equal("PendingAccountResolution", requested.Outcome);
        Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"));
        var preparation = Assert.Single(preparations);
        if (scenario == "EsperaOtraPropuesta")
        {
            var blocker = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = seed.Person.Id,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateConnectors,
                QueueName = ExecutionQueueNames.IamAccess, Status = ExecutionQueueStatuses.Paused,
                ParentExecutionQueueItemId = original.Id, PayloadJson = old.PayloadJson };
            preparation.PriorityWeight = int.MaxValue;
            db.Add(blocker); await db.SaveChangesAsync();
            var claimed = await queue.ClaimNextAsync("espera-recuperacion", TimeSpan.FromMinutes(5));
            Assert.True(claimed?.Id != preparation.Id);
            await db.Entry(preparation).ReloadAsync();
            Assert.Equal(0, preparation.Attempts);
            Assert.Equal(blocker.Id, preparation.WaitingForExecutionQueueItemId);
            Assert.Equal(ExecutionQueueWaitingReasonCodes.ModelDependencyPending, preparation.WaitingReasonCode);
            Assert.Equal(2, await db.ApprovalWorkflows.CountAsync());
            Assert.All(await db.ApprovalWorkflows.ToArrayAsync(), workflow =>
                Assert.Contains(workflow.SourceId, new[] { old.PublicId, blocker.PublicId }));
            return;
        }
        preparation.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (scenario is "PoliticaCambiada" or "CandidatasAmbiguas")
        {
            if (scenario == "PoliticaCambiada")
                (await db.SystemParameters.SingleAsync(x => x.Key == LogicalAccountRecipientPolicy.ExistingLinkKey)).Value = LogicalAccountRecipientPolicy.DefaultExistingLink;
            else
                await AddRecipientCandidateAsync(db, seed.Person.Id, seed.Account.TechnicalPlatformId,
                    seed.TargetRelation.ConnectorId, seed.Identity.TechnicalConnectionId, "otra_candidata");
            await db.SaveChangesAsync();
            Assert.Equal("ManualRequired", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id)).Outcome);
            Assert.Equal(1, await db.ApprovalWorkflows.CountAsync());
            Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"));
            return;
        }
        if (scenario == "CausaVencida")
        {
            (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == seed.Target.Id)).ValidTo = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            Assert.Equal("Resolved", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id)).Outcome);
            Assert.Equal(1, await db.ApprovalWorkflows.CountAsync());
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
            return;
        }
        var recovery = await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id);
        if (scenario == "InmediataRevisionAnterior")
        {
            Assert.Equal("Resolved", recovery.Outcome);
            Assert.Equal(1, await db.ApprovalWorkflows.CountAsync());
            Assert.Equal(1, await db.Accounts.CountAsync());
            Assert.Equal(1, await db.ApplicationConnectorAccountRecipients.CountAsync(x => !x.IsDeleted
                && x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
            var queryTotal = await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization");
            Assert.True(queryTotal > 0);
            Assert.Equal("Resolved", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id)).Outcome);
            Assert.Equal(queryTotal, await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"));
            Assert.Empty(await db.PlatformAccessChangeEvidence.ToArrayAsync());
            return;
        }
        Assert.Equal(LogicalAccountAutomationResult.WaitingForAccountApplication, recovery.Outcome);
        var fresh = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == recovery.ApprovalTaskId);
        Assert.NotEqual(old.Id, fresh.Id);
        Assert.Equal(preparation.ParentExecutionQueueItemId, fresh.ParentExecutionQueueItemId);
        Assert.NotEqual(preparation.Id, fresh.ParentExecutionQueueItemId);
        using (var payload = JsonDocument.Parse(fresh.PayloadJson))
            Assert.False(payload.RootElement.TryGetProperty("modelDependencyTaskIds", out var dependencies)
                && dependencies.ValueKind == JsonValueKind.Array && dependencies.GetArrayLength() > 0);
        var freshWorkflow = await db.ApprovalWorkflows.SingleAsync(x => x.PublicId != oldWorkflow.PublicId);
        Assert.Equal(requester.Id, fresh.RequestedBySysUserId);
        Assert.Equal(requester.Id, freshWorkflow.RequesterSysUserId);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
        var waitingAgain = await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id);
        Assert.Equal(recovery.Outcome, waitingAgain.Outcome);
        Assert.Equal(recovery.ApprovalTaskId, waitingAgain.ApprovalTaskId);
        Assert.Equal(2, await db.ApprovalWorkflows.CountAsync());
        Assert.NotEqual(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(requester))
            .ApproveAsync(fresh.PublicId, new("No debe autoaprobarse", freshWorkflow.PublicId))).Status);
        if (scenario == "FalloNuevo")
        {
            fresh.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
            Assert.Equal("ManualRequired", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id)).Outcome);
            Assert.Equal(2, await db.ApprovalWorkflows.CountAsync());
            return;
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(fresh.PublicId,
            new("Aprobación de la propuesta nueva", freshWorkflow.PublicId))).Status);
        fresh.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (scenario is "CandidataCambiada" or "RevisionPosterior")
        {
            var changed = await db.Accounts.SingleAsync(x => x.Id == seed.Account.Id);
            if (scenario == "RevisionPosterior") changed.IdentityRevision = Guid.NewGuid();
            else changed.IsPrivileged = true;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyCreationPlanByInternalIdAsync(fresh.Id));
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
            return;
        }
        await model.ApplyCreationPlanByInternalIdAsync(fresh.Id);
        fresh = await db.ExecutionQueueItems.SingleAsync(x => x.Id == fresh.Id);
        fresh.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var completed = await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id);
        Assert.Equal("Resolved", completed.Outcome);
        var queryCount = await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization");
        Assert.True(queryCount > 0);
        Assert.Equal("Resolved", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id)).Outcome);
        Assert.Equal(queryCount, await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"));
        Assert.Equal(1, await db.ApplicationConnectorAccountRecipients.CountAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id && !x.IsDeleted));
        Assert.Equal(1, await db.Accounts.CountAsync());
        var previousResult = JsonNode.Parse(oldResult)!.AsObject();
        var retainedResult = JsonNode.Parse((await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == old.Id)).ResultJson)!.AsObject();
        foreach (var (name, value) in previousResult)
            Assert.True(JsonNode.DeepEquals(value, retainedResult[name]), $"Se alteró la evidencia anterior: {name}.");
        Assert.Empty(await db.PlatformAccessChangeEvidence.ToArrayAsync());
    }

    private static async Task VerifyHistoricalSynchronizationRecoveryAsync(SATAxis.Infrastructure.Data.SataxisDbContext db,
        ApplicationConnectorAccountRecipientAccessService model, RecipientMovementScenario seed,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, SysUser requester, string scenario)
    {
        var oldTargets = scenario == "ReservaDeCuenta" ? targets.Where(x => x.ApplicationConnectorAccountRecipientId.HasValue).ToArray() : targets.ToArray();
        var definition = JsonSerializer.Serialize(new { personId = seed.Person.Id,
            accountId = scenario == "ReservaDeCuenta" ? (long?)seed.Account.Id : null,
            accountPublicIds = new[] { seed.Account.PublicId }, applicationScope = AccountAccessSynchronizationSelection.ConnectorApplications,
            reason = "Sincronización anterior", targets = oldTargets });
        var root = new ExecutionQueueItem { EntityType = scenario == "ReservaDeCuenta" ? nameof(Account) : nameof(Person),
            EntityId = scenario == "ReservaDeCuenta" ? seed.Account.Id : seed.Person.Id,
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.SynchronizeAccess,
            Status = ExecutionQueueStatuses.Completed, EntitySequence = 10000, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new { operationVariant = ManualBusinessActionService.Variant, modelDefinitionJson = definition }),
            ResultJson = "{\"message\":\"Resultado anterior conservado.\"}" };
        db.Add(root); await db.SaveChangesAsync();
        var technical = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = seed.Person.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, RequestSource = ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource,
            Status = ExecutionQueueStatuses.Completed, EntitySequence = 10001, ParentExecutionQueueItemId = root.Id,
            ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), seed.Person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [seed.Person.Id] = new([], [], [],
                    AccountIds: [seed.Account.Id], SynchronizationTargets: oldTargets) }).Write("{}") };
        var task = new AccessRemediationTask { PersonId = seed.Person.Id, AccountId = seed.Account.Id,
            ConnectorId = oldTargets[0].ConnectorId, BusinessApplicationId = oldTargets[0].BusinessApplicationId,
            AccountTechnicalConnectionId = oldTargets[0].AccountTechnicalConnectionId,
            RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization", Status = AccessRemediationStatuses.Failed,
            TaskNumber = "CONSULTA-HISTORICA-RECUPERACION" };
        db.AddRange(technical, task); await db.SaveChangesAsync();
        var work = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = scenario == "TipoDesconocido" ? "TrabajoNoReconocido" : ExecutionQueueTypes.AccessRemediationExecution,
            ParentExecutionQueueItemId = technical.Id, Status = scenario == "TrabajoActivo" ? ExecutionQueueStatuses.Running : ExecutionQueueStatuses.Failed,
            Attempts = scenario == "NoDespachado" ? 0 : 1,
            ResultJson = scenario is "ResultadoAusente" or "NoDespachado" ? "{}" : "{\"externalMutationStarted\":false}",
            ErrorMessage = "La consulta anterior falló." };
        db.Add(work); await db.SaveChangesAsync();
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = technical.Id });
        var administrative = new ExecutionQueueItemResource { ExecutionQueueItemId = root.Id,
            ResourceKey = "model-entity:" + root.EntityType + ":" + root.EntityId, ResourceSequence = 10000 };
        var physical = new ExecutionQueueItemResource { ExecutionQueueItemId = root.Id,
            ResourceKey = "account:" + seed.Account.Id, ResourceSequence = 10000 };
        db.AddRange(administrative, physical);
        if (scenario == "ReintentoIncierto")
            db.Add(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed,
                Attempts = 2, ResultJson = "{\"externalMutationStarted\":true}" }); // Sin Parent: conserva la tarea de origen.
        if (scenario == "HistoriaEscritura")
            db.Add(new AutomatedRemediationRun { AccessRemediationTaskId = task.Id, IsDryRun = false,
                Operation = "Grant", Status = AccessRemediationStatuses.Failed, ResultJson = "{\"externalMutationStarted\":true}" });
        if (scenario == "EscrituraVerificada")
            db.Add(new AutomatedRemediationRun { AccessRemediationTaskId = task.Id, IsDryRun = false,
                Operation = "Grant", Status = AccessRemediationStatuses.Verified, ResultJson = "{\"externalMutationStarted\":false}" });
        if (scenario == "EvidenciaPorTrabajo")
            db.Add(new PlatformAccessChangeEvidence { ExecutionQueueItemId = work.Id, Operation = TechnicalPermissionOperationTypes.Grant,
                RequestJson = "{}", ResultJson = "{\"Executed\":true}" });
        await db.SaveChangesAsync();
        var before = root.ResultJson;
        var origins = await model.GetSynchronizationRecoveryOriginsByInternalIdAsync(seed.Person.Id, targets);
        Assert.Equal(before, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == root.Id)).ResultJson);
        var allowed = scenario is "PaqueteSeguro" or "ReservaDeCuenta" or "NoDespachado";
        Assert.Equal(allowed, origins.Contains(root.PublicId));
        Assert.Equal(allowed, origins.Contains(technical.PublicId));
        var newDefinition = JsonSerializer.Serialize(new { personId = seed.Person.Id, accountId = (long?)null,
            accountPublicIds = new[] { seed.Account.PublicId }, applicationScope = AccountAccessSynchronizationSelection.ConnectorApplications,
            reason = "Nueva sincronización", targets });
        var trigger = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = seed.Person.Id,
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.SynchronizeAccess,
            Status = ExecutionQueueStatuses.Paused, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new { operationVariant = ManualBusinessActionService.Variant, modelDefinitionJson = newDefinition }) };
        db.Add(trigger); await db.SaveChangesAsync();
        await model.RecoverSynchronizationOperabilityByInternalIdAsync(seed.Person.Id, targets, trigger.Id, origins);
        await db.Entry(root).ReloadAsync(); await db.Entry(work).ReloadAsync();
        administrative = await db.ExecutionQueueItemResources.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == administrative.Id);
        physical = await db.ExecutionQueueItemResources.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == physical.Id);
        Assert.Equal(allowed, OperationalRecoveryMetadata.IsRecovered(root.ResultJson, root.PublicId));
        Assert.Equal(allowed, administrative.IsDeleted);
        Assert.False(physical.IsDeleted);
        Assert.Equal(ExecutionQueueStatuses.Completed, root.Status);
        Assert.Equal(scenario == "TrabajoActivo" ? ExecutionQueueStatuses.Running : ExecutionQueueStatuses.Failed, work.Status);
        Assert.Equal("La consulta anterior falló.", work.ErrorMessage);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
        var auditCount = await db.AuditLogs.CountAsync(x => x.Action == "SynchronizationOperabilityRecoveredAutomatically");
        await model.RecoverSynchronizationOperabilityByInternalIdAsync(seed.Person.Id, targets, trigger.Id, origins);
        Assert.Equal(auditCount, await db.AuditLogs.CountAsync(x => x.Action == "SynchronizationOperabilityRecoveredAutomatically"));
        if (allowed)
        {
            using var previous = JsonDocument.Parse(before);
            using var recovered = JsonDocument.Parse(root.ResultJson);
            Assert.Equal(previous.RootElement.GetProperty("message").GetString(), recovered.RootElement.GetProperty("message").GetString());
            Assert.True(OperationalRecoveryMetadata.Read(root.ResultJson, root.PublicId)!.IncidentsRemainOpen);
        }
    }
}
