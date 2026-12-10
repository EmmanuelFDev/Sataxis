using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class LaborRoleModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(0), InlineData(1), Trait("Category", "LiveConnector")]
    public async Task LaborWorkerResumesPartialChildrenUsingOnlyTheAppliedPopulationAndTargets(int initiallyAssigned)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        if (initiallyAssigned == 1) await AssignAsync(db, seed.People[0], seed.Labor);
        var task = await ProposeAsync(db, seed, true);
        for (var index = initiallyAssigned; index < 2; index++) await AssignAsync(db, seed.People[index], seed.Labor);
        var queue = new ExecutionQueueService(db);
        var handler = new AccessImpactQueueJobHandler(new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!),
            new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue);
        var first = (await queue.GetByInternalIdAsync(task.Id))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(new(first, QueuePayload.Parse(task.PayloadJson),
            new SqlRuntime(fixture, task.Id, stopAfterFirstChild: true)), default));
        db.ChangeTracker.Clear(); Assert.Single(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync());
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        var frozen = snapshot.ApplicationCheckpointJson;
        await AssignAsync(db, seed.People[2], seed.Labor);
        (await db.TechnicalConnections.SingleAsync()).ConfigurationJson = "{\"server\":\"nuevo.example.invalid\",\"port\":636}";
        db.Add(new TechnicalRolePermission { TechnicalRoleId = seed.Technical.Id, TechnicalPermissionId = seed.Permissions[1].Id });
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Attempts = 2; await db.SaveChangesAsync();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var retry = (await queue.GetByInternalIdAsync(task.Id))!;
            await handler.HandleAsync(new(retry, QueuePayload.Parse(task.PayloadJson), new SqlRuntime(fixture, task.Id)), default);
            db.ChangeTracker.Clear();
        }
        var children = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync();
        Assert.Equal(2, children.Length);
        Assert.Equal(seed.People.Take(2).Select(x => x.Id).Order(), children.Select(x => x.EntityId!.Value).Order());
        Assert.All(children, child =>
        {
            var request = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson)!;
            Assert.Equal(child.EntityId, request.PersonId);
            Assert.Equal(new[] { seed.Permissions[0].Id }, request.ReconciliationScope!.TechnicalPermissionIds);
            Assert.Equal(new[] { seed.Permissions[0].Id }, request.ReconciliationScope.GrantTechnicalPermissionIds);
            Assert.Empty(request.ReconciliationScope.RemovedTechnicalPermissionIds!);
        });
        Assert.Equal(frozen, (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.Single(await db.AuditLogs.Where(x => x.Action == "ApplyLaborRoleModelChange").ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LaborMixedSaveWaitsForThreeIndependentFlowsAndRejectsTheWholeSave(bool rejectLast)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid" };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(requester, approver, role); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.ChangeTechnicalComposition, ExecutionOperationTypes.Deactivate })
            db.Add(new ActionGovernancePolicy { Code = operation, Name = "Aprobar " + operation, EntityType = nameof(LaborRole), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1, Status = GovernancePolicyStatuses.Active,
                ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var model = Models(db, new Actor(requester)); var before = (await model.GetAsync(seed.Labor.PublicId))!;
        await model.SaveAsync(seed.Labor.PublicId, PutLaborRoleModelRequest.From(before).ToSaveRequest() with
        { Name = "Cambio completo", Status = "Inactive", TechnicalPermissionIds = [seed.Permissions[0].PublicId], Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, flows.Length); var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        for (var index = 0; index < 2; index++)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Flujo revisado", flows[index].PublicId))).Status);
            task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, task)); db.ChangeTracker.Clear();
            Assert.Equal("Rol Laboral", (await db.LaborRoles.SingleAsync()).Name);
            Assert.Equal("Active", (await db.LaborRoles.SingleAsync()).Status);
            task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        }
        var decision = rejectLast ? await decisions.RejectAsync(task.PublicId, new("Rechazar el conjunto", flows[2].PublicId))
            : await decisions.ApproveAsync(task.PublicId, new("Último flujo revisado", flows[2].PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (rejectLast)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, task));
            Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
            Assert.Empty(await db.LaborRoleTechnicalPermissionRequirements.ToArrayAsync());
        }
        else
        {
            await ApplyAsync(db, task); Assert.Equal("Cambio completo", (await db.LaborRoles.SingleAsync()).Name);
            Assert.Equal("Inactive", (await db.LaborRoles.SingleAsync()).Status);
            Assert.Equal(seed.Permissions[0].Id, (await db.LaborRoleTechnicalPermissionRequirements.SingleAsync()).TechnicalPermissionId);
        }
        Assert.Equal(3, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LaborActivationChecksNewlyAssignedPeopleAndRollsBackAnyNewSoDConflict(bool conflicting)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        seed.Labor.Status = "Inactive";
        foreach (var permission in seed.Permissions) db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Labor.Id, TechnicalPermissionId = permission.Id });
        if (conflicting) db.Add(new SoDRule { Code = "INCOMPATIBLE", Name = "Permisos incompatibles",
            TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id, BusinessApplicationId = seed.Permissions[0].BusinessApplicationId,
            FirstTechnicalPermissionId = seed.Permissions[0].Id, SecondTechnicalPermissionId = seed.Permissions[1].Id,
            IncompatibilityType = "MutuallyExclusivePermissions", Status = "Active" });
        await db.SaveChangesAsync(); var models = Models(db); var before = (await models.GetAsync(seed.Labor.PublicId))!;
        await models.SaveAsync(seed.Labor.PublicId, PutLaborRoleModelRequest.From(before).ToSaveRequest() with { Status = "Active", Name = "Activación mixta" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes);
        await AssignAsync(db, seed.People[0], seed.Labor);
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-rol-laboral";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        var guard = new SoDActivationGuard(db);
        async Task<bool> Apply(CancellationToken ct)
        {
            var duration = System.Diagnostics.Stopwatch.StartNew();
            await ApplyAsync(db, task, ct: ct);
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var queue = new ExecutionQueueService(progressDb);
            await queue.HeartbeatByInternalIdAsync(task.Id, "worker-rol-laboral", TimeSpan.FromMinutes(10), timeout.Token);
            Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(task.Id, "worker-rol-laboral", TimeSpan.FromMinutes(10),
                new(19, 0, 1, "Activación todavía bajo control SoD", "sod-v1"), timeout.Token));
            output.WriteLine($"Aplicación con SoD todavía abierto, heartbeat y progreso por otra conexión: {duration.Elapsed.TotalMilliseconds:F0} ms.");
            return true;
        }
        if (conflicting)
        {
            var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => guard.ExecuteAsync(task.Id, Apply));
            Assert.Equal("SOD_ACTIVATION_CONFLICT", error.ErrorCode); db.ChangeTracker.Clear();
            Assert.Equal("Inactive", (await db.LaborRoles.SingleAsync()).Status);
            Assert.Equal("Rol Laboral", (await db.LaborRoles.SingleAsync()).Name);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.Null(snapshot.AppliedAt); Assert.Null(snapshot.ApplicationCheckpointJson);
            Assert.Empty(await db.AuditLogs.Where(x => x.Action == "ApplyLaborRoleModelChange").ToArrayAsync());
        }
        else
        {
            Assert.True(await guard.ExecuteAsync(task.Id, Apply));
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Equal(new[] { seed.People[0].Id }, PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonIds);
            Assert.Equal(new[] { seed.People[0].Id }, PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonScopes.Keys);
        }
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de Rol Laboral"; public string CorrelationId => "labor-modelo";
        public string RequestPath => "/api/laborroles"; public string HttpMethod => "PATCH";
    }

    private sealed class SqlRuntime(PartialUpdateSqlFixture fixture, long taskId, bool stopAfterFirstChild = false) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public async Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var db = fixture.CreateContext();
            if (stopAfterFirstChild && await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == taskId, cancellationToken))
                throw new InvalidOperationException("Interrupción de prueba después del primer hijo.");
        }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(taskId, "worker-rol-laboral", TimeSpan.FromMinutes(10),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }
}
