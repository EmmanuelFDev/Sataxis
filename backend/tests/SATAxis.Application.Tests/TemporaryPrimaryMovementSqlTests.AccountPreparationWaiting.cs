using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, "Vigente", false)]
    [InlineData(true, "Vigente", false)]
    [InlineData(false, "Terminada", false)]
    [InlineData(true, "Terminada", false)]
    [InlineData(false, "Ambigua", false)]
    [InlineData(true, "Ambigua", false)]
    [InlineData(false, "PoliticaExplicita", false)]
    [InlineData(false, "EdicionDeCuenta", false)]
    [InlineData(false, "RechazoAjeno", false)]
    [InlineData(false, "TerminadaConOtroOrigen", false)]
    [InlineData(false, "Vigente", true)]
    [InlineData(true, "Vigente", true)]
    public async Task LogicalAccountPreparationsWaitAndRevalidateWithoutManualSelection(bool scheduled, string change, bool alreadyClaimed)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: !scheduled, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        db.Remove(await db.PersonAdditionalLaborRoleAssignments.SingleAsync());
        db.Add(new TechnicalRolePermission { TechnicalRoleId = await db.TechnicalRoles.Select(row => row.Id).SingleAsync(),
            TechnicalPermissionId = seed.UnrelatedPermission.Id });
        var approver = new SysUser { Username = "aprobar.espera", Email = "aprobar.espera@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(approver, role, ImmediatePositionAssignmentPolicy(), new SystemParameter {
            Key = WorkerDispatchParameterKeys.ForGroup(WorkerDispatchGroups.AccessModelChange), Value = WorkerDispatchModes.AutomaticAfterApproval });
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.Add(new ActionGovernancePolicy { Code = "PREPARAR-EN-ORDEN", Name = "Aprobar cada vínculo receptor",
            EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors,
            ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active" });
        await db.SaveChangesAsync();
        var actor = new LogicalContinuationActor(approver);
        ExecutionQueueItem origin;
        if (scheduled)
        {
            var assignments = new PersonOrganizationalAssignmentLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
                new AccessChangeTaskApplicationService(db, actor), currentSysUser: actor);
            var command = (await CreateInteractiveAssignmentRequestAsync(db, seed)) with { ValidFrom = DateTimeOffset.UtcNow.AddDays(2) };
            var preview = await assignments.PreviewAssignmentApprovalAsync(command, approver.PublicId);
            var rows = Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!;
            Assert.Equal(2, rows.Count);
            var decisions = rows.Select(row => new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId,
                row.IsReturn, row.PreviewVersion, LogicalAccountDecisionMode.Reuse, ExistingAccountId: seed.Account.PublicId)).ToArray();
            var created = await assignments.CreateAsync(command with { LogicalAccountDecisions = decisions });
            Assert.True(created.Status == UseCaseHttpStatus.Created, JsonSerializer.Serialize(created.Value));
            origin = await db.ExecutionQueueItems.SingleAsync(row => row.RequestSource == PersonDefinitionContinuation.Source);
        }
        else
        {
            origin = await db.ExecutionQueueItems.SingleAsync(row => row.Id == seed.OriginId);
            origin.JobType = ExecutionQueueTypes.AccessModelReconciliation;
            origin.RequestSource = FormalLogicalAccountCause.FormalLifecycleSource;
            origin.EntityId = seed.Target.Id;
            origin.RequestedBySysUserId = approver.Id;
            origin.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(PersonOrganizationalAssignment), seed.Target.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [seed.Person.Id] = new([], [],
                    [seed.TargetPermission.Id, seed.UnrelatedPermission.Id], AccountIds: [seed.Account.Id],
                    ReconcileAccountSelection: true, GrantTechnicalPermissionIds: [seed.TargetPermission.Id, seed.UnrelatedPermission.Id]) }).Write("{}");
            await db.SaveChangesAsync();
            await TemporalAccessDestinationBinding.CaptureAsync(db, origin, default);
            var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id,
                Status = ExecutionQueueStatuses.Running };
            db.Add(evaluation);
            await db.SaveChangesAsync();
            var model = WaitingPreparationModel(db);
            var result = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Preparar dos destinos autorizados",
                internalOriginExecutionQueueItemId: evaluation.Id,
                reconciliationScope: PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[seed.Person.Id]);
            Assert.Equal("PendingAccountResolution", result.Outcome);
            evaluation.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        var frozen = origin.ResultJson;
        var queue = new ExecutionQueueService(db);
        var first = (await queue.ClaimNextAsync("preparar-primera", TimeSpan.FromMinutes(10)))!;
        Assert.NotNull(first);
        Assert.Null(await queue.ClaimNextAsync("preparar-segunda", TimeSpan.FromMinutes(10)));
        var secondId = await db.ExecutionQueueItems.AsNoTracking()
            .Where(row => row.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement && row.Id != first.Id)
            .Select(row => row.Id).SingleAsync();
        var second = (await queue.GetByInternalIdAsync(secondId))!;
        Assert.Equal(first.JobType, second.JobType);
        LogicalAccountAutomationResult initial;
        if (alreadyClaimed)
        {
            // Compatibilidad con trabajos tomados por el Worker anterior: conservar
            // la carrera real de handlers y su espera sin fabricar otra ejecución.
            await using (var legacy = fixture.CreateContext())
                await legacy.ExecutionQueueItems.Where(row => row.Id == secondId).ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.Status, ExecutionQueueStatuses.Running)
                    .SetProperty(row => row.Attempts, 1)
                    .SetProperty(row => row.LockedByWorkerName, "preparar-segunda")
                    .SetProperty(row => row.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)));
            second = (await queue.GetByInternalIdAsync(secondId))!;
            var outcomes = await Task.WhenAll(
                DispatchConcurrentPreparationAsync(fixture, first, "preparar-primera"),
                DispatchConcurrentPreparationAsync(fixture, second, "preparar-segunda"));
            if (outcomes[0].Outcome == LogicalAccountAutomationResult.WaitingForAccountApplication)
            {
                (first, second) = (second, first);
                (outcomes[0], outcomes[1]) = (outcomes[1], outcomes[0]);
            }
            initial = outcomes[0];
            Assert.Equal(LogicalAccountAutomationResult.WaitingForAccountApplication, outcomes[1].Outcome);
            Assert.Equal(initial.ApprovalTaskId, outcomes[1].ApprovalTaskId);
        }
        else
        {
            initial = await DispatchWaitingPreparationAsync(fixture, db, first, "preparar-primera");
            await using var waitingDb = fixture.CreateContext();
            Assert.Null(await new ExecutionQueueService(waitingDb).ClaimNextAsync("esperar-propuesta", TimeSpan.FromMinutes(10)));
            var saved = await waitingDb.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == secondId);
            Assert.Equal(0, saved.Attempts);
            Assert.Equal(initial.ApprovalTaskId,
                await waitingDb.ExecutionQueueItems.Where(row => row.Id == saved.WaitingForExecutionQueueItemId)
                    .Select(row => (Guid?)row.PublicId).SingleAsync());
        }
        Assert.Equal("AwaitingAccountApplication", initial.Outcome);
        var accountPlan = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.PublicId == initial.ApprovalTaskId);
        Assert.Equal(origin.Id, accountPlan.ParentExecutionQueueItemId);
        Assert.Equal(origin.CorrelationId, accountPlan.CorrelationId);
        Assert.Equal("Vincular Cuenta receptora", ExecutionQueueOperationLabels.Resolve(
            accountPlan.JobType, accountPlan.OperationType, accountPlan.EntityType, accountPlan.PayloadJson));
        var savedOriginId = origin.Id;
        db.ChangeTracker.Clear();
        origin = await db.ExecutionQueueItems.SingleAsync(row => row.Id == savedOriginId);
        await db.Entry(origin).ReloadAsync();
        Assert.Equal(frozen, origin.ResultJson);
        await using (var check = fixture.CreateContext())
        {
            var saved = await check.ExecutionQueueItems.SingleAsync(row => row.Id == second.Id);
            Assert.Equal(ExecutionQueueStatuses.Queued, saved.Status);
            Assert.Equal(ExecutionQueueWaitingReasonCodes.ModelDependencyPending, saved.WaitingReasonCode);
            Assert.Equal(alreadyClaimed ? 1 : 0, saved.Attempts);
            Assert.Equal(second.MaxAttempts, saved.MaxAttempts);
            Assert.False(ExecutionQueueCompletionCheckpoint.Contains(saved.ResultJson));
            Assert.Null(saved.FinishedAt); Assert.Null(saved.LockedUntil); Assert.Empty(saved.LockedByWorkerName);
        }
        Assert.Null(await queue.ClaimNextAsync("sin-consumir-intentos", TimeSpan.FromMinutes(10)));
        Assert.Null(await queue.ClaimNextAsync("sin-consumir-intentos", TimeSpan.FromMinutes(10)));
        Assert.Equal(alreadyClaimed ? 1 : 0, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == second.Id)).Attempts);

        if (change == "WorkerReal")
        {
            await RunHostedAccountWaitAsync(fixture, initial, second, actor);
            return;
        }

        var tasks = new AccessChangeTaskApplicationService(db, actor);
        var workflow = await db.ApprovalWorkflows.SingleAsync(row => row.SourceId == initial.ApprovalTaskId);
        var ended = change is "Terminada" or "TerminadaConOtroOrigen";
        if (ended)
        {
            if (scheduled) origin.Status = ExecutionQueueStatuses.Cancelled;
            else (await db.PersonOrganizationalAssignments.SingleAsync(row => row.Id == seed.Target.Id)).ValidTo = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            if (change == "TerminadaConOtroOrigen")
            {
                var incident = await db.AccessDeviations.SingleAsync(row => row.Id == second.EntityId);
                var relationship = await db.BusinessApplicationConnectors.SingleAsync(row => row.Id == incident.BusinessApplicationConnectorId);
                var permissionId = await db.TechnicalPermissions.Where(row => row.BusinessApplicationId == relationship.BusinessApplicationId
                    && row.ConnectorId == relationship.ConnectorId).Select(row => row.Id).SingleAsync();
                var independentRole = new LaborRole { Code = "OTRO-ORIGEN-ESPERA", Name = "Necesidad independiente de la causa vencida" };
                db.Add(independentRole); await db.SaveChangesAsync();
                db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = independentRole.Id, TechnicalPermissionId = permissionId });
                db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = seed.Person.Id, LaborRoleId = independentRole.Id,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
                await db.SaveChangesAsync();
            }
        }
        else if (change == "RechazoAjeno")
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.RejectAsync(initial.ApprovalTaskId!.Value,
                new("Rechazar sólo la propuesta anterior", workflow.PublicId))).Status);
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApproveAsync(initial.ApprovalTaskId!.Value,
                new("Autorizar únicamente el primer vínculo", workflow.PublicId))).Status);
            var plan = (await queue.ClaimNextAsync("aplicar-primera", TimeSpan.FromMinutes(10)))!;
            await AssertPreparationClaimAsync(db, plan, initial.ApprovalTaskId!.Value);
            Assert.Equal(initial.ApprovalTaskId, plan.PublicId);
            await DispatchWaitingPreparationAsync(fixture, db, plan, "aplicar-primera");
            if (change == "Ambigua") await AddRecipientCandidateAsync(db, seed.Person.Id,
                seed.Account.TechnicalPlatformId, seed.Identity.ConnectorId, seed.Identity.TechnicalConnectionId, "segunda_candidata_espera");
            if (change == "PoliticaExplicita")
            {
                (await db.SystemParameters.SingleAsync(row => row.Key == LogicalAccountRecipientPolicy.ExistingLinkKey)).Value = LogicalAccountRecipientPolicy.ExplicitLink;
                await db.SaveChangesAsync();
            }
        }
        var resumed = (await queue.ClaimNextAsync("reanudar-preparacion", TimeSpan.FromMinutes(10)))!;
        Assert.Equal(second.Id, resumed.Id);
        Assert.Equal(alreadyClaimed ? 2 : 1, resumed.Attempts);
        if (change == "EdicionDeCuenta")
        {
            // Fuerza la otra ventana: aparece una edición de la misma Cuenta después de liberar el primer plan.
            var editing = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateAttributes,
                EntityType = nameof(Account), EntityId = seed.Account.Id, Status = ExecutionQueueStatuses.Running,
                LockedByWorkerName = "editar-cuenta", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), Attempts = 1 };
            db.Add(editing); await db.SaveChangesAsync();
            var nextWait = await DispatchWaitingPreparationAsync(fixture, db, resumed, "reanudar-preparacion");
            Assert.Equal(LogicalAccountAutomationResult.WaitingForAccountApplication, nextWait.Outcome);
            Assert.Equal(editing.PublicId, nextWait.ApprovalTaskId);
            Assert.Null(await queue.ClaimNextAsync("esperar-edicion", TimeSpan.FromMinutes(10)));
            await queue.CompleteOwnedByInternalIdAsync(editing.Id, "editar-cuenta", new(true));
            resumed = (await queue.ClaimNextAsync("reanudar-preparacion", TimeSpan.FromMinutes(10)))!;
            Assert.Equal(second.Id, resumed.Id);
        }
        var final = await DispatchWaitingPreparationAsync(fixture, db, resumed, "reanudar-preparacion");
        var completedPreparation = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == second.Id);
        Assert.Equal(ExecutionQueueStatuses.Completed, completedPreparation.Status);
        Assert.Equal(second.MaxAttempts, completedPreparation.MaxAttempts);
        if (ended)
        {
            Assert.Equal("NoLongerRequired", final.Outcome);
            // La preparación vencida no exige aprobar ni rechazar la propuesta ajena para poder terminar.
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.RejectAsync(initial.ApprovalTaskId!.Value,
                new("Rechazar la propuesta que ya no se necesita", workflow.PublicId))).Status);
            if (!scheduled)
            {
                var incidentId = (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == second.Id)).EntityId;
                Assert.Equal(change == "TerminadaConOtroOrigen" ? AccessDeviationStatuses.Open : AccessDeviationStatuses.Closed,
                    (await db.AccessDeviations.SingleAsync(row => row.Id == incidentId)).Status);
            }
        }
        else if (!scheduled && change is "Ambigua" or "PoliticaExplicita") Assert.Equal("ManualRequired", final.Outcome);
        else
        {
            Assert.Equal("AwaitingAccountApplication", final.Outcome);
            Assert.NotEqual(initial.ApprovalTaskId, final.ApprovalTaskId);
            var proposal = await db.ExecutionQueueItems.SingleAsync(row => row.PublicId == final.ApprovalTaskId);
            Assert.Equal(ExecutionOperationTypes.UpdateConnectors, proposal.OperationType);
            var approval = await db.ApprovalWorkflows.SingleAsync(row => row.SourceId == proposal.PublicId);
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApproveAsync(proposal.PublicId, new("Autorizar el segundo vínculo", approval.PublicId))).Status);
            var claimed = (await queue.ClaimNextAsync("aplicar-segunda", TimeSpan.FromMinutes(10)))!;
            await AssertPreparationClaimAsync(db, claimed, proposal.PublicId);
            Assert.Equal(proposal.Id, claimed.Id);
            await DispatchWaitingPreparationAsync(fixture, db, claimed, "aplicar-segunda");
            await using var check = fixture.CreateContext();
            Assert.Equal(change == "RechazoAjeno" ? 1 : 2, await check.ApplicationConnectorAccountRecipients.CountAsync(row => row.PersonId == seed.Person.Id && !row.IsDeleted
                && (row.BusinessApplicationConnectorId == seed.TargetRelation.Id || row.BusinessApplicationConnectorId == seed.UnrelatedRelation.Id)));
        }
        Assert.False(await db.AccessRemediationTasks.AnyAsync(row => row.TechnicalRoleId != null || row.TechnicalPermissionId != null));
        Assert.Equal(change == "Ambigua" ? 2 : 1, await db.Accounts.CountAsync());
        Assert.Equal(frozen, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == origin.Id)).ResultJson);
    }

    private static async Task AssertPreparationClaimAsync(SataxisDbContext db, ExecutionQueueItemDto? item, Guid expected)
    {
        if (item is not null) return;
        var state = await db.ExecutionQueueItems.AsNoTracking().Where(row => row.PublicId == expected)
            .Select(row => new { row.PublicId, row.Status, row.WaitingReasonCode, row.WaitingForExecutionQueueItemId, row.ProgressMessage }).SingleAsync();
        Assert.Fail(JsonSerializer.Serialize(state));
    }

    private static ApplicationConnectorAccountRecipientAccessService WaitingPreparationModel(SataxisDbContext db)
    {
        var worker = new WorkerCurrentSysUserService();
        return new(db, new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
    }

    private static async Task<LogicalAccountAutomationResult> DispatchConcurrentPreparationAsync(
        PartialUpdateSqlFixture fixture, ExecutionQueueItemDto item, string worker)
    {
        await using var db = fixture.CreateContext();
        return await DispatchWaitingPreparationAsync(fixture, db, item, worker);
    }

    private static async Task<LogicalAccountAutomationResult> DispatchWaitingPreparationAsync(
        PartialUpdateSqlFixture fixture, SataxisDbContext db, ExecutionQueueItemDto item, string worker)
    {
        var services = new ServiceCollection(); services.AddSingleton(fixture.Options); services.AddScoped<SataxisDbContext>();
        services.AddScoped<IExecutionQueueService>(provider => new ExecutionQueueService(provider.GetRequiredService<SataxisDbContext>()));
        using var provider = services.BuildServiceProvider();
        await using var runtime = new ExecutionQueueJobRuntime(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance, item.Id, worker, TimeSpan.FromMinutes(10), 4, 1,
            CancellationToken.None, heartbeatInterval: TimeSpan.FromHours(1));
        await runtime.StartAsync(default);
        var model = WaitingPreparationModel(db);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, accountModels: model);
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var result = await dispatcher.ProcessAsync(item, runtime, default);
        Assert.True(result.Success, result.ResultJson);
        // Igual que ExecutionQueueWorker: cierre en otro contexto y reserva del intento exacto.
        await using (var completionDb = fixture.CreateContext())
            await new ExecutionQueueService(completionDb).CompleteOwnedByInternalIdAsync(item.Id, worker,
                result with { ExpectedAttempt = item.Attempts });
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().ToArray()) await entry.ReloadAsync();
        return item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
            ? JsonSerializer.Deserialize<LogicalAccountAutomationResult>(result.ResultJson)!
            : new("Applied", "Se aplicó la propuesta de prueba.");
    }
}
