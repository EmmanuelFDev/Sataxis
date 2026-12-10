using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecalculationPreservesThePendingWorkflowAfterApproverReassignment(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        var levels = await SeedApprovalLevelsAsync(db, 2);
        var policy = new AccessGovernancePolicy
        {
            Code = "RECALC-APPROVER", Name = "Aprobador vigente", Status = "Active",
            TechnicalRoleId = role ? seed.AccessId : null,
            TechnicalPermissionId = role ? null : seed.AccessId,
            RequiredApprovalCount = 1, ApprovalLevels = levels.Take(1).ToList()
        };
        db.Add(policy);
        await db.SaveChangesAsync();
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Preparar la aprobación de prueba.");
        var original = await db.ApprovalWorkflows.SingleAsync(value => value.SourceId == task.PublicId && value.IsCurrent);
        Assert.Equal(levels[0].UserId, Assert.Single(Assert.Single(original.Levels).ReadApprovers()).UserId);
        var originalHash = task.EffectiveOperationHash;
        policy.ApprovalLevels = levels.Skip(1).ToList();
        // Recalcular sólo admite una tarea solicitada, no una aprobación en curso.
        // Conservamos el flujo anterior para comprobar su renovación al recuperar el plan.
        task.Status = AccessRemediationStatuses.Created;
        await db.SaveChangesAsync();
        var persistedPolicy = await db.AccessGovernancePolicies.AsNoTracking().SingleAsync(value => value.Id == policy.Id);
        Assert.Equal(levels[1].UserId, Assert.Single(Assert.Single(persistedPolicy.ApprovalLevels).ReadApprovers()).UserId);
        // La edición de política ya actualiza las designaciones pendientes del mismo ciclo.
        var reassigned = await db.ApprovalWorkflows.SingleAsync(value => value.SourceId == task.PublicId && value.IsCurrent);
        Assert.Equal(original.Id, reassigned.Id);
        Assert.Equal(levels[1].UserId, Assert.Single(Assert.Single(reassigned.Levels).ReadApprovers()).UserId);
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Actualizar el aprobador de la operación.");
        var current = await db.ApprovalWorkflows.SingleAsync(value => value.SourceId == task.PublicId && value.IsCurrent);
        Assert.Equal(original.Id, current.Id);
        Assert.Equal("Pending", current.Status);
        Assert.Equal(levels[1].UserId, Assert.Single(Assert.Single(current.Levels).ReadApprovers()).UserId);
        Assert.Equal(originalHash, task.EffectiveOperationHash);
        Assert.Equal(1, task.RequiredApprovalCount);
        Assert.Equal(0, task.ApprovalCount);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, task.Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Theory, Trait("Category", "ExtendedScenario")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecalculationRefreshesOnlyTheRequestedPlanAndQueuesItOnce(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        var original = (task.PublicId, task.TaskNumber, task.PersonId, task.AccountId,
            task.ConnectorId, task.TechnicalPermissionId, task.TechnicalRoleId, task.AssignmentSourcesSnapshotJson);
        var service = RecalculationService(db);
        await service.RecalculateAsync(task.PublicId, "Se corrigió la configuración del destino.");
        Assert.True(task.IsAutomatic);
        Assert.False(task.IsDryRunOnly);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        Assert.Contains("Automatic", task.EffectiveOperationSnapshotJson);
        Assert.NotEqual("plan-anterior", task.EffectiveOperationHash);
        Assert.Equal(original, (task.PublicId, task.TaskNumber, task.PersonId, task.AccountId,
            task.ConnectorId, task.TechnicalPermissionId, task.TechnicalRoleId, task.AssignmentSourcesSnapshotJson));
        var queue = Assert.Single(await db.ExecutionQueueItems.Where(x => !x.IsDeleted).ToArrayAsync());
        Assert.Equal(task.Id, queue.EntityId);
        Assert.Equal("Queued", WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Status);
        Assert.Null(db.Database.CurrentTransaction);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RecalculateAsync(task.PublicId, "Doble clic"));
        Assert.Single(await db.ExecutionQueueItems.Where(x => !x.IsDeleted).ToArrayAsync());
        var unrelated = await db.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId);
        Assert.Equal(seed.UnrelatedVersion, unrelated.RowVersion);
        var currentSeed = seed with { QueueId = queue.Id, QueuePublicId = queue.PublicId };
        await using (var worker = fixture.CreateContext())
        {
            var owned = await worker.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            owned.Status = "Running";
            owned.LockedByWorkerName = "worker-prueba";
            owned.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            owned.Attempts = 1;
            await worker.SaveChangesAsync();
            await new AccessImpactService(worker, PartialUpdateSqlFixture.Audit(worker),
                new EffectiveAccessCalculationService(worker), null!)
                .ExecuteAccessRemediationTaskByInternalIdAsync(task.Id, Request(currentSeed));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("Verified", (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
        Assert.Equal("Absent", await ObservedAsync(verify, seed));
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationKeepsPersistedManualDispatchAfterTheGlobalModeChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(
            "TechnicalAccessChange", "Manual", "WaitingManual", "", "Política anterior", 0, 0));
        await db.SaveChangesAsync();
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Actualizar sin cambiar el despacho manual.");
        Assert.True(task.IsAutomatic);
        Assert.Equal("Manual", WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Mode);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var queued = await RecalculationService(db, await ChangeTaskTestActor.CreateAsync(db)).QueueAsync(task.PublicId,
            new QueueAccessRemediationRequest());
        Assert.NotNull(queued);
    }

    [Theory, Trait("Category", "ExtendedScenario")]
    [InlineData("Queued", 0)]
    [InlineData("Running", 1)]
    [InlineData("Completed", 1)]
    public async Task RecalculationDoesNotReplaceAReservedOrPreviouslyExecutedDefinition(string status, int attempts)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        db.Add(new ExecutionQueueItem { JobType = "AccessRemediationExecution", EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id, Status = status, Attempts = attempts });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RecalculationService(db).RecalculateAsync(task.PublicId, "Recalcular"));
        await using var verify = fixture.CreateContext();
        Assert.Equal("plan-anterior", (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).EffectiveOperationHash);
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationInvalidatesOldApprovalsAndWaitsForTheCurrentPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        var user = new SysUser { Username = "aprobador-recalculo" };
        db.Add(user);
        var levels = await SeedApprovalLevelsAsync(db, 2);
        db.Add(new AccessGovernancePolicy { Code = "RECALC", Name = "Doble aprobación vigente", Status = "Active",
            TechnicalPermissionId = seed.AccessId, RequiredApprovalCount = 2, ApprovalLevels = levels });
        await db.SaveChangesAsync();
        db.Add(new AccessRemediationApproval { AccessRemediationTaskId = task.Id, ApproverSysUserId = user.Id,
            ApprovedAt = DateTimeOffset.UtcNow });
        task.ApprovalCount = 1;
        await db.SaveChangesAsync();
        var originalComment = task.Comment;
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Revisar con el gobierno vigente.");
        Assert.Equal("PendingApproval", task.Status);
        Assert.Equal("Retorno de posición.", task.Justification);
        Assert.Equal(originalComment, task.Comment);
        Assert.Equal("Revisar con el gobierno vigente.",
            (await db.AuditLogs.SingleAsync(x => x.Action == "RemediationRecalculated")).Justification);
        Assert.Equal(2, task.RequiredApprovalCount);
        Assert.Equal(0, task.ApprovalCount);
        Assert.Empty(await db.AccessRemediationApprovals.ToArrayAsync());
        Assert.Single(await db.AccessRemediationApprovals.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationWaitsForOperationReasonWithoutUsingItsOwnComment()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        task.Justification = string.Empty;
        var originalComment = task.Comment;
        var levels = await SeedApprovalLevelsAsync(db, 1);
        db.Add(new AccessGovernancePolicy { Code = "RECALC-SIN-MOTIVO", Name = "Aprobación vigente", Status = "Active",
            TechnicalPermissionId = seed.AccessId, RequiredApprovalCount = 1, ApprovalLevels = levels });
        await db.SaveChangesAsync();
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Revisión del plan técnico.");
        Assert.Equal(AccessRemediationStatuses.Created, task.Status);
        Assert.Equal(string.Empty, task.Justification);
        Assert.Equal(originalComment, task.Comment);
        Assert.Equal("Revisión del plan técnico.",
            (await db.AuditLogs.SingleAsync(x => x.Action == "RemediationRecalculated")).Justification);
        Assert.Empty(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationUsesTheGeneralReasonModeWithoutReplacingTheOriginalReason()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        var originalComment = task.Comment;
        var setting = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == GovernanceParameterKeys.OperationReasonMode);
        if (setting is null)
        {
            setting = new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" };
            db.Add(setting);
        }
        else setting.Value = "Required";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            RecalculationService(db).RecalculateAsync(task.PublicId, " "));
        Assert.Equal("Retorno de posición.", task.Justification);
        setting = await db.SystemParameters.SingleAsync(x => x.Key == GovernanceParameterKeys.OperationReasonMode);
        setting.Value = "Optional";
        await db.SaveChangesAsync();
        await RecalculationService(db).RecalculateAsync(task.PublicId, "");
        task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal("Retorno de posición.", task.Justification);
        Assert.Equal(originalComment, task.Comment);
    }

    [Theory, Trait("Category", "ExtendedScenario")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecalculationKeepsHeartbeatAndProgressWritableDuringItsTransaction(bool cancel)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        Guid publicId;
        long otherId;
        await using (var setup = fixture.CreateContext())
        {
            publicId = (await PrepareRequestedTaskAsync(setup, seed)).PublicId;
            var otherTask = new AccessRemediationTask { TaskNumber = "AJENO", Status = "Running" };
            setup.Add(otherTask);
            await setup.SaveChangesAsync();
            var other = new ExecutionQueueItem { JobType = "AccessRemediationExecution", EntityType = nameof(AccessRemediationTask), EntityId = otherTask.Id,
                Status = "Running", LockedByWorkerName = "otro-worker", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            setup.Add(other);
            await setup.SaveChangesAsync();
            otherId = other.Id;
        }
        var barrier = new RecalculationSaveBarrier();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(barrier).Options);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var operation = RecalculationService(db).RecalculateAsync(publicId, "Prueba de reserva y progreso.", cancellation.Token);
        await using var concurrentContext = fixture.CreateContext();
        Task<AccessRemediationTask?>? concurrent = null;
        try
        {
            await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (!cancel) concurrent = RecalculationService(concurrentContext).RecalculateAsync(publicId, "Recálculo concurrente.");
            await using var independent = fixture.CreateContext();
            independent.Database.SetCommandTimeout(3);
            var updated = await independent.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.ExecutionQueueItem SET LastHeartbeatAt = SYSUTCDATETIME(), LockedUntil = DATEADD(second,60,SYSUTCDATETIME()), ProgressPercent = 50, ProgressMessage = N'Progreso durante recálculo' WHERE Id = {otherId} AND LockedByWorkerName = N'otro-worker'");
            Assert.Equal(1, updated);
            if (cancel) cancellation.Cancel();
            barrier.Release.TrySetResult();
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
            else
            {
                await operation;
                await Assert.ThrowsAsync<InvalidOperationException>(() => concurrent!);
            }
        }
        finally { barrier.Release.TrySetResult(); }
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(cancel ? "Created" : "PendingExecution", saved.Status);
        Assert.Equal(cancel ? 0 : 1, await verify.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == seed.TaskId));
        Assert.Equal(cancel ? 0 : 1, await verify.AuditLogs.CountAsync(x => x.Action == "RemediationRecalculated"));
        Assert.Equal(50, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == otherId)).ProgressPercent);
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationRetainsAnUnavailableTaskUntilItsConfigurationIsCorrected()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        var definition = await db.TechnicalPermissionOperations.SingleAsync(x => x.TechnicalPermissionId == seed.AccessId);
        definition.ExecutionMode = "Unavailable";
        var levels = await SeedApprovalLevelsAsync(db, 2);
        db.Add(new AccessGovernancePolicy { Code = "PENDIENTE", Name = "Aprobación tras corregir la definición", Status = "Active",
            TechnicalPermissionId = seed.AccessId, RequiredApprovalCount = 2, ApprovalLevels = levels });
        await db.SaveChangesAsync();
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Comprobar definición todavía incompleta.");
        Assert.Equal("Created", task.Status);
        Assert.True(task.IsDryRunOnly);
        Assert.NotEmpty(task.ErrorMessage);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        definition.ExecutionMode = "Automatic";
        await db.SaveChangesAsync();
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Definición corregida.");
        Assert.False(task.IsDryRunOnly);
        Assert.Equal("PendingApproval", task.Status);
        Assert.Equal(2, task.RequiredApprovalCount);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationCannotMoveTheTaskToAnotherApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(db, seed);
        var app = new BusinessApplication { Code = "OTRA", Name = "Aplicación ajena" };
        db.Add(app);
        await db.SaveChangesAsync();
        (await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId)).BusinessApplicationId = app.Id;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RecalculationService(db).RecalculateAsync(task.PublicId, "No trasladar el acceso."));
        await using var verify = fixture.CreateContext();
        Assert.Equal("plan-anterior", (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).EffectiveOperationHash);
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task RecalculationHttpEndpointRequiresOperationalPermissionAndPublishesTheUpdatedState()
    {
        var actor = new RecalculationReader(Guid.NewGuid());
        await using var fixture = new PartialUpdateSqlFixture { ConfigureServices = services =>
            services.AddScoped<SATAxis.Application.Notifications.IUserNotificationCenterService>(provider =>
                new SATAxis.Infrastructure.Operations.UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), actor)) };
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        Guid id;
        await using (var db = fixture.CreateContext())
        {
            id = (await PrepareRequestedTaskAsync(db, seed)).PublicId;
            var user = new SysUser { PublicId = actor.SysUserPublicId!.Value, Username = actor.Username, IsActive = true };
            var role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Remediador", IsActive = true };
            db.AddRange(user, role); await db.SaveChangesAsync();
            db.SysUserRoles.Add(new() { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        }
        await fixture.StartAsync<AccessRemediationTasksController>(sp =>
            new(null!, null!, RecalculationService(sp.GetRequiredService<SataxisDbContext>())));
        var route = $"/api/accessremediationtasks/{id}/recalculate";
        fixture.SetRole("AUDITOR");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden,
            await fixture.SendAsync(HttpMethod.Post, route, "{\"comment\":\"Configurar de nuevo.\"}"));
        fixture.SetRole("SUPER_ADMIN");
        var response = await fixture.SendAsync(HttpMethod.Post, route, "{\"comment\":\"Configuración corregida.\"}");
        Assert.True(response == System.Net.HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.Contains("PendingExecution", fixture.LastResponseBody);
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    private sealed class RecalculationSaveBarrier : SaveChangesInterceptor
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _entered;
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context is SataxisDbContext db && db.ChangeTracker.Entries<AccessRemediationTask>()
                .Any(x => x.State == EntityState.Modified && x.Entity.Status == "PendingExecution")
                && Interlocked.Exchange(ref _entered, 1) == 0)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private static async Task<AccessRemediationTask> PrepareRequestedTaskAsync(SataxisDbContext db, Seed seed)
    {
        var mode = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == "WorkerDispatch.TechnicalAccessChange");
        if (mode is null) db.Add(new SystemParameter { Key = "WorkerDispatch.TechnicalAccessChange", Value = "AutomaticAfterApproval" });
        else mode.Value = "AutomaticAfterApproval";
        // Se construye el escenario previo al primer despacho; el seed común sólo simula una reserva.
        Assert.Equal(0, seed.QueueId);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        task.Status = "Created";
        task.IsAutomatic = false;
        task.IsDryRunOnly = true;
        task.EffectiveOperationSnapshotJson = "{\"Operation\":\"Revoke\",\"ExecutionMode\":\"Unavailable\"}";
        task.EffectiveOperationHash = "plan-anterior";
        await db.SaveChangesAsync();
        return task;
    }

    private static AccessRemediationTaskService RecalculationService(SataxisDbContext db, ICurrentSysUserService? actor = null) =>
        new(db, PartialUpdateSqlFixture.Audit(db), null!, actor ?? PartialUpdateSqlFixture.CurrentUser(), new ExecutionQueueService(db));

    private static async Task<List<ApprovalLevelDefinition>> SeedApprovalLevelsAsync(SataxisDbContext db, int count)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Aprobadores de prueba", IsActive = true };
        var users = Enumerable.Range(1, count).Select(index => new SysUser { Username = $"nivel-{index}", Email = $"nivel-{index}@example.invalid", IsActive = true }).ToArray();
        db.Add(role); db.AddRange(users); await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(users.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
        await db.SaveChangesAsync();
        return users.Select(user => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList();
    }

    private sealed class RecalculationReader(Guid id) : SATAxis.Application.Abstractions.ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id; public string Username => "lector-recalculo";
        public IReadOnlyList<string> Roles => [SysRoleCodes.Remediator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba del recálculo"; public string CorrelationId => "recalculo";
        public string RequestPath => "/api/accessremediationtasks"; public string HttpMethod => "POST";
    }
}
