using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDispatchRecoverySqlTests
{
    [Fact]
    public void RetryMetadataIsDerivedFromGroupModeAndStatusIncludingPreviouslyStoredFalseValues()
    {
        foreach (var group in new[] { WorkerDispatchGroups.AccessModelChange, WorkerDispatchGroups.TechnicalAccessChange })
        foreach (var mode in new[] { WorkerDispatchModes.Manual, WorkerDispatchModes.AutomaticAfterApproval })
        foreach (var status in new[] { WorkerDispatchStatuses.PendingApproval, WorkerDispatchStatuses.WaitingManual,
                     WorkerDispatchStatuses.Queued, WorkerDispatchStatuses.Blocked, WorkerDispatchStatuses.DispatchFailed })
        {
            var expected = mode == WorkerDispatchModes.AutomaticAfterApproval && (status == WorkerDispatchStatuses.DispatchFailed
                || group == WorkerDispatchGroups.TechnicalAccessChange && status == WorkerDispatchStatuses.Blocked);
            var value = WorkerDispatchMetadata.Create(group, mode, status, "Motivo", "Política", 1, 1);
            Assert.Equal(expected, value.CanRetry);
            var old = value with { CanRetry = !expected };
            Assert.Equal(expected, WorkerDispatchMetadata.Read(WorkerDispatchMetadata.Serialize(old))!.CanRetry);
            Assert.Equal(expected, WorkerDispatchMetadata.ReadFromResult(JsonSerializer.Serialize(new { workerDispatch = old }))!.CanRetry);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeactivatingAccessPolicyPreservesPendingApprovalEvenWhenFallbackExists()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var level = new ApprovalLevelDefinition { UserId = actor.Id };
        var fallback = new AccessGovernancePolicy { Code = "FALLBACK", Name = "Política vigente", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [level] };
        var specific = new AccessGovernancePolicy { Code = "SPECIFIC", Name = "Política anterior", Status = "Active",
            TechnicalPermissionId = permission.Id, RequiredApprovalCount = 1, ApprovalLevels = [level] };
        db.AddRange(fallback, specific); await db.SaveChangesAsync();
        var task = NewTask(permission.Id);
        task.RemediationType = "AutomaticPermissionGrant";
        task.Status = AccessRemediationStatuses.PendingApproval;
        task.RequiredApprovalCount = 1;
        task.RequiresJustification = true;
        task.Justification = "Motivo dado por una persona";
        task.AllowRequesterSelfApproval = true;
        task.GovernancePolicyIds = specific.PublicId.ToString();
        task.ApprovalLevelsForNewWorkflow = [level];
        db.Add(task); await db.SaveChangesAsync();
        var previousWorkflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);

        var audit = PartialUpdateSqlFixture.Audit(db);
        var policies = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            rowVersion = Convert.ToBase64String(specific.RowVersion),
            changes = new { status = "Inactive" }
        }));
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => policies.PatchAsync(specific.PublicId, payload.RootElement));

        await using var verify = fixture.CreateContext();
        var updated = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(specific.PublicId.ToString(), updated.GovernancePolicyIds);
        Assert.Equal(0, updated.ApprovalCount);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, updated.Status);
        Assert.Equal("Active", (await verify.AccessGovernancePolicies.SingleAsync(x => x.Id == specific.Id)).Status);
        Assert.True((await verify.ApprovalWorkflows.SingleAsync(x => x.Id == previousWorkflow.Id)).IsCurrent);
        Assert.Single(await verify.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeletingAccessPolicyKeepsThePreviouslyApprovedHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var level = new ApprovalLevelDefinition { UserId = actor.Id };
        var policy = new AccessGovernancePolicy { Code = "DELETE-ME", Name = "Política anterior", Status = "Active",
            TechnicalPermissionId = permission.Id, RequiredApprovalCount = 1, ApprovalLevels = [level] };
        db.Add(policy); await db.SaveChangesAsync();
        var task = NewTask(permission.Id);
        task.Status = AccessRemediationStatuses.PendingApproval;
        task.IsAutomatic = false;
        task.RequiredApprovalCount = 1;
        task.RequiresJustification = true;
        task.Justification = "Motivo dado por una persona";
        task.AllowRequesterSelfApproval = true;
        task.GovernancePolicyIds = policy.PublicId.ToString();
        task.ApprovalLevelsForNewWorkflow = [level];
        db.Add(task); await db.SaveChangesAsync();
        var previousWorkflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        previousWorkflow.Status = "Approved";
        db.AccessRemediationApprovals.Add(new AccessRemediationApproval { AccessRemediationTaskId = task.Id,
            ApproverSysUserId = actor.InternalId, ApprovedAt = DateTimeOffset.UtcNow });
        task.ApprovalCount = 1;
        task.Status = AccessRemediationStatuses.Approved;
        await db.SaveChangesAsync();

        var audit = PartialUpdateSqlFixture.Audit(db);
        var policies = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        Assert.True(await policies.DeleteByInternalIdAsync(policy.Id));

        await using var verify = fixture.CreateContext();
        var updated = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(policy.PublicId.ToString(), updated.GovernancePolicyIds);
        Assert.Equal(1, updated.RequiredApprovalCount);
        Assert.Equal(1, updated.ApprovalCount);
        Assert.Equal(AccessRemediationStatuses.Approved, updated.Status);
        Assert.Equal(previousWorkflow.PublicId, (await verify.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent)).PublicId);
        Assert.False((await verify.AccessRemediationApprovals.IgnoreQueryFilters().SingleAsync()).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EditingAccessPolicyReassignsPendingApproversAndPreservesItsCurrentFlow()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var other = new SysUser { Username = "access-recovery-other", Email = "access-recovery-other@example.invalid" };
        db.Add(other); await db.SaveChangesAsync();
        var adminRole = await db.SysRoles.SingleAsync(role => role.Code == SysRoleCodes.IamAdministrator);
        db.Add(new SysUserRole { SysUserId = other.Id, SysRoleId = adminRole.Id });
        var policy = new AccessGovernancePolicy { Code = "EDIT-ME", Name = "Política editable", Status = "Active",
            TechnicalPermissionId = permission.Id, RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = actor.Id }] };
        db.Add(policy); await db.SaveChangesAsync();
        var task = NewTask(permission.Id);
        task.Status = AccessRemediationStatuses.PendingApproval;
        task.RequiredApprovalCount = 1;
        task.RequiresJustification = true;
        task.Justification = "Motivo de prueba";
        task.AllowRequesterSelfApproval = true;
        task.GovernancePolicyIds = policy.PublicId.ToString();
        task.ApprovalLevelsForNewWorkflow = [new() { UserId = actor.Id }];
        db.Add(task); await db.SaveChangesAsync();
        var original = await db.ApprovalWorkflows.SingleAsync(flow => flow.SourceId == task.PublicId && flow.IsCurrent);

        var audit = PartialUpdateSqlFixture.Audit(db);
        var policies = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        using var edit = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            rowVersion = Convert.ToBase64String(policy.RowVersion),
            changes = new { approvalLevels = new[] { new ApprovalLevelDefinition { UserId = other.PublicId } } }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var edited = await policies.PatchAsync(policy.PublicId, edit.RootElement);
        Assert.True(edited.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(edited));
        Assert.True(original.IsCurrent);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.False((await new ApprovalWorkflowService(db).DecisionStateAsync(original, actor.InternalId, default)).CanDecide);
        Assert.Equal("Active", (await db.AccessGovernancePolicies.AsNoTracking().SingleAsync(value => value.Id == policy.Id)).Status);

        await using var verify = fixture.CreateContext();
        Assert.True((await verify.ApprovalWorkflows.SingleAsync(flow => flow.Id == original.Id)).IsCurrent);
        var current = await verify.ApprovalWorkflows.SingleAsync(flow => flow.SourceId == task.PublicId && flow.IsCurrent);
        Assert.Equal(other.PublicId, Assert.Single(current.Levels).UserId);
        Assert.Equal(0, (await verify.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id)).ApprovalCount);
        Assert.False((await new ApprovalWorkflowService(verify).DecisionStateAsync(current, actor.InternalId, default)).CanDecide);
        Assert.True((await new ApprovalWorkflowService(verify).DecisionStateAsync(current, other.Id, default)).CanDecide);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PolicyChangeRollsBackWhenReplacementHasNoEligibleApprover()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var unavailable = new SysUser { Username = "access-recovery-unavailable", Email = "access-recovery-unavailable@example.invalid", IsActive = true };
        db.Add(unavailable); await db.SaveChangesAsync();
        var fallback = new AccessGovernancePolicy { Code = "NO-APPROVER", Name = "Política sustituta", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = unavailable.PublicId }] };
        var specific = new AccessGovernancePolicy { Code = "WITH-APPROVER", Name = "Política original", Status = "Active",
            TechnicalPermissionId = permission.Id, RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = actor.Id }] };
        db.AddRange(fallback, specific); await db.SaveChangesAsync();
        var task = NewTask(permission.Id);
        task.Status = AccessRemediationStatuses.PendingApproval;
        task.RequiredApprovalCount = 1;
        task.RequiresJustification = true;
        task.Justification = "Motivo de prueba";
        task.AllowRequesterSelfApproval = true;
        task.GovernancePolicyIds = specific.PublicId.ToString();
        task.ApprovalLevelsForNewWorkflow = [new() { UserId = actor.Id }];
        db.Add(task); await db.SaveChangesAsync();
        var original = await db.ApprovalWorkflows.SingleAsync(flow => flow.SourceId == task.PublicId && flow.IsCurrent);

        // Simula una pérdida externa de elegibilidad después de configurar la política válida.
        await db.SysUsers.Where(x => x.Id == unavailable.Id).ExecuteUpdateAsync(update => update.SetProperty(x => x.IsActive, false));

        var audit = PartialUpdateSqlFixture.Audit(db);
        var policies = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        var error = await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => policies.DeactivateByInternalIdAsync(specific.Id));
        Assert.Contains(task.PublicId.ToString(), error.Message, StringComparison.OrdinalIgnoreCase);

        await using var verify = fixture.CreateContext();
        Assert.Equal("Active", (await verify.AccessGovernancePolicies.SingleAsync(value => value.Id == specific.Id)).Status);
        Assert.Equal(specific.PublicId.ToString(), (await verify.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id)).GovernancePolicyIds);
        Assert.True((await verify.ApprovalWorkflows.SingleAsync(flow => flow.Id == original.Id)).IsCurrent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeletingPolicyWithReservedExecutionPreservesThePolicyAndTask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (_, permission) = await SeedAsync(db);
        var policy = new AccessGovernancePolicy { Code = "RESERVED", Name = "Política reservada", Status = "Active",
            TechnicalPermissionId = permission.Id };
        db.Add(policy); await db.SaveChangesAsync();
        var task = NewTask(permission.Id);
        task.Status = AccessRemediationStatuses.PendingExecution;
        task.GovernancePolicyIds = policy.PublicId.ToString();
        db.Add(task); await db.SaveChangesAsync();
        var queued = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Queued };
        db.Add(queued); await db.SaveChangesAsync();

        var audit = PartialUpdateSqlFixture.Audit(db);
        var policies = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        var error = await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => policies.DeleteByInternalIdAsync(policy.Id));
        Assert.Contains(task.TaskNumber, error.Message, StringComparison.Ordinal);

        await using var verify = fixture.CreateContext();
        var savedPolicy = await verify.AccessGovernancePolicies.SingleAsync(value => value.Id == policy.Id);
        Assert.False(savedPolicy.IsDeleted);
        Assert.Equal(policy.PublicId.ToString(), (await verify.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id)).GovernancePolicyIds);
        Assert.Equal(ExecutionQueueStatuses.Queued, (await verify.ExecutionQueueItems.SingleAsync(value => value.Id == queued.Id)).Status);
        var editAudit = PartialUpdateSqlFixture.Audit(verify);
        var editService = new AccessGovernancePolicyService(verify,
            new CrudService<AccessGovernancePolicy>(verify, editAudit), audit: editAudit);
        using var edit = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            rowVersion = Convert.ToBase64String(savedPolicy.RowVersion), changes = new { name = "Otro nombre" }
        }));
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => editService.PatchAsync(policy.PublicId, edit.RootElement));
        await using var final = fixture.CreateContext();
        Assert.Equal("Active", (await final.AccessGovernancePolicies.SingleAsync(value => value.Id == policy.Id)).Status);
        Assert.Equal("Política reservada", (await final.AccessGovernancePolicies.SingleAsync(value => value.Id == policy.Id)).Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovingPolicyDispatchesAutomaticTaskAfterCommitWhenNoApprovalRemains()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var policy = new AccessGovernancePolicy { Code = "AUTO-REMOVE", Name = "Política sin niveles", Status = "Active",
            TechnicalPermissionId = permission.Id };
        db.Add(policy); await db.SaveChangesAsync();
        var task = NewTask(permission.Id);
        task.GovernancePolicyIds = policy.PublicId.ToString();
        db.Add(task); await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var queue = new ExecutionQueueService(db, actor, audit);
        var policies = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit),
            audit: audit, executionQueue: queue);

        Assert.True(await policies.DeleteByInternalIdAsync(policy.Id));

        await using var verify = fixture.CreateContext();
        var updated = await verify.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id);
        Assert.Equal(string.Empty, updated.GovernancePolicyIds);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, updated.Status);
        Assert.Single(await verify.ExecutionQueueItems.Where(value => value.EntityType == nameof(AccessRemediationTask)
            && value.EntityId == task.Id && value.JobType == ExecutionQueueTypes.AccessRemediationExecution).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task BlockedDispatchRecoversWithTheSameApprovedTaskAndCompletedWorkflow()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var task = NewTask(permission.Id); task.Status = AccessRemediationStatuses.PendingApproval;
        task.RequiredApprovalCount = 1; task.ApprovalLevelsForNewWorkflow = [new() { UserId = actor.Id }];
        task.GovernancePolicyIds = Guid.NewGuid().ToString(); task.EffectiveGovernancePolicyName = "Política de prueba";
        task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(WorkerDispatchGroups.TechnicalAccessChange,
            WorkerDispatchModes.AutomaticAfterApproval, WorkerDispatchStatuses.PendingApproval, "", "Política vigente", 0, 1));
        task.EffectiveOperationHash = "intencion-aprobada"; task.AssignmentSourcesSnapshotJson = "{\"fuente\":\"Aprobada\"}";
        db.Add(task); await db.SaveChangesAsync();
        // La aprobación es real; la cola ausente produce un bloqueo previo a cualquier ejecución.
        var withoutQueue = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, actor);
        Assert.NotNull(await withoutQueue.ApproveAsync(task.PublicId, "Aprobación de prueba"));
        Assert.Equal(1, task.ApprovalCount); Assert.Equal(AccessRemediationStatuses.Approved, task.Status);
        Assert.Equal(WorkerDispatchStatuses.Blocked, WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Status);
        var approvalsBefore = JsonSerializer.Serialize(await db.AccessRemediationApprovals.AsNoTracking().ToArrayAsync());
        var workflowsBefore = JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().Where(x => x.SourceId == task.PublicId).ToArrayAsync());
        Assert.Equal("Approved", (await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId)).Status);
        // El formato persistido anterior decía CanRetry=false; se interpreta con la regla vigente sin reescribir votos.
        task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)! with { CanRetry = false });
        var connection = await db.TechnicalConnections.SingleAsync();
        connection.ConfigurationJson = "{\"server\":\"servidor-corregido\",\"port\":1444}";
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, actor, queue);
        var row = (await service.GetOperationalAsync(task.PublicId))!;
        Assert.True(row.WorkerDispatch!.CanRetry); Assert.True(row.ActionCapabilities!.CanQueue.Allowed);
        var receipt = await service.QueueAsync(task.PublicId, new("Continuar después de recuperar la cola"));
        Assert.NotNull(receipt); Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        Assert.Equal("intencion-aprobada", task.EffectiveOperationHash); Assert.Equal("{\"fuente\":\"Aprobada\"}", task.AssignmentSourcesSnapshotJson);
        Assert.Equal(approvalsBefore, JsonSerializer.Serialize(await db.AccessRemediationApprovals.AsNoTracking().ToArrayAsync()));
        Assert.Equal(workflowsBefore, JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().Where(x => x.SourceId == task.PublicId).ToArrayAsync()));
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Mode);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(task.PublicId, new("No duplicar")));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryExecutionAndObservationBlocksQueueActionsAndAutomaticDuplicateDispatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, actor, queue);
        foreach (var type in new[] { ExecutionQueueTypes.AccessRemediationExecution, ExecutionQueueTypes.AccessRemediationObservation,
                     ExecutionQueueTypes.GrantPermission, ExecutionQueueTypes.RevokePermission })
        {
            var task = NewTask(permission.Id); db.Add(task); await db.SaveChangesAsync();
            var active = new ExecutionQueueItem { JobType = type, EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "worker-activo", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            db.Add(active); await db.SaveChangesAsync();
            Assert.False((await service.GetOperationalAsync(task.PublicId))!.ActionCapabilities!.CanQueue.Allowed);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(task.PublicId, new("Esperar ejecución")));
            task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
            Assert.False(await new AutomaticAccessRemediationDispatcher(db, PartialUpdateSqlFixture.Audit(db), queue)
                .TryQueueAsync(task, "Prueba de duplicados", default, isRetry: true));
            Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityId == task.Id).ToArrayAsync());
            if (type == ExecutionQueueTypes.AccessRemediationObservation)
                Assert.Equal(WorkerDispatchStatuses.Blocked, WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetryStillRejectsSimulationsManualTasksMissingApprovalsAndUncertainEffects()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, actor, queue);
        foreach (var variant in new[] { "Simulación", "Manual", "AprobaciónPendiente", "EfectoIncierto" })
        {
            var task = NewTask(permission.Id);
            if (variant == "Simulación") task.IsDryRunOnly = true;
            if (variant == "Manual") task.IsAutomatic = false;
            if (variant == "AprobaciónPendiente") { task.RequiredApprovalCount = 1; task.ApprovalLevelsForNewWorkflow = [new() { UserId = actor.Id }]; }
            if (variant == "EfectoIncierto") { task.Status = AccessRemediationStatuses.Failed; task.ResultSummary = "{\"externalMutationStarted\":true}"; }
            db.Add(task); await db.SaveChangesAsync();
            Assert.False((await service.GetOperationalAsync(task.PublicId))!.ActionCapabilities!.CanQueue.Allowed, variant);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(task.PublicId, new("No omitir controles")));
        }
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DispatchDependencyReadsAllowHeartbeatWithTheBusinessTransactionOpenAndKeepRelevantWorkBlocking()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var seed = fixture.CreateContext())
        {
            await SeedAsync(seed); await new ExecutionQueueService(seed).GetSettingsAsync();
        }
        await using var db = fixture.CreateContext();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Running,
            LockedByWorkerName = "worker-modelo", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), PayloadJson = "{\"requiredApprovalCount\":0}" };
        var task = NewTask(permission.Id); db.AddRange(parent, task); await db.SaveChangesAsync();
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.True(await new AutomaticAccessRemediationDispatcher(db, PartialUpdateSqlFixture.Audit(db), new ExecutionQueueService(db))
                .TryQueueAsync(task, "Prueba de heartbeat", default, isRetry: true, originExecutionQueueItemId: parent.Id));
            await HeartbeatAsync(fixture, parent.Id, 51);
            await tx.RollbackAsync();
        });
        db.ChangeTracker.Clear(); task = await db.AccessRemediationTasks.SingleAsync();
        var observation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(observation); await db.SaveChangesAsync();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.False(await new AutomaticAccessRemediationDispatcher(db, PartialUpdateSqlFixture.Audit(db), new ExecutionQueueService(db))
                .TryQueueAsync(task, "Observación pendiente", default, isRetry: true));
            await HeartbeatAsync(fixture, observation.Id, 52);
            await tx.RollbackAsync();
        });
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(51, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == parent.Id)).ProgressPercent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task BlockedRetryPreservesItsOriginalReasonAndRollsBackTaskAndQueueWhenAuditFails()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, permission) = await SeedAsync(db);
        var task = NewTask(permission.Id); task.RequiresJustification = true; task.Justification = "Motivo original";
        db.Add(task); await db.SaveChangesAsync(); var metadata = task.WorkerDispatchMetadataJson;
        var service = new AccessRemediationTaskService(db, new FailingAudit(), null!, actor, new ExecutionQueueService(db));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(task.PublicId, new("Corregir justificación")));
        Assert.Equal("Fallo de auditoría de prueba.", failure.Message);
        var saved = await db.AccessRemediationTasks.AsNoTracking().SingleAsync();
        Assert.Equal("Motivo original", saved.Justification); Assert.Equal(AccessRemediationStatuses.Approved, saved.Status);
        Assert.Equal(metadata, saved.WorkerDispatchMetadataJson); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static AccessRemediationTask NewTask(long permissionId) => new()
    {
        TaskNumber = "REC-" + Guid.NewGuid().ToString("N"), TechnicalPermissionId = permissionId,
        Status = AccessRemediationStatuses.Approved, IsAutomatic = true, IsDryRunOnly = false,
        Justification = "Motivo de prueba",
        RemediationType = "GovernedPermissionGrant", ResultSummary = "{\"externalMutationStarted\":false}",
        WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(WorkerDispatchGroups.TechnicalAccessChange,
            WorkerDispatchModes.AutomaticAfterApproval, WorkerDispatchStatuses.Blocked, "Bloqueo previo de prueba", "Política vigente", 0, 0))
    };

    private static async Task<(RecoveryActor Actor, TechnicalPermission Permission)> SeedAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "access-recovery" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        var platform = new TechnicalPlatform { Code = "RECOVERY", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "RECOVERY", Name = "Aplicación de prueba" };
        db.AddRange(user, role, platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "RECOVERY", Name = "Conexión de prueba", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "RECOVERY", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "RECOVERY", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "Recurso" };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id,
            Code = "RECOVERY", Name = "Permiso de prueba" };
        db.AddRange(permission, new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        return (new(user.PublicId, user.Id), permission);
    }

    private static async Task HeartbeatAsync(PartialUpdateSqlFixture fixture, long id, int percent)
    {
        await using var heartbeat = fixture.CreateContext(); using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == id).ExecuteUpdateAsync(update => update
            .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, percent)
            .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)), deadline.Token));
    }

    private sealed record RecoveryActor(Guid Id, long InternalId) : ICurrentSysUserService
    {
        public long? SysUserId => InternalId;
        public Guid? SysUserPublicId => Id; public string Username => "access-recovery"; public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Prueba de recuperación"; public string CorrelationId => "access-recovery";
        public string RequestPath => ""; public string HttpMethod => "";
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }
}
