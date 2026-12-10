using System.Text.Json;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Fact]
    public async Task SapRecoveryWorkerPreservesFailureAndAllowsOnlyNewGovernedWrites()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        Assert.False(db.Database.HasPendingModelChanges());
        var original = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        var savedHistory = JsonSerializer.Serialize(original);
        var attempt = await db.Set<SapRoleWriteAttempt>().SingleAsync();
        var actor = await AddSapRecoveryActorAsync(db);
        var operational = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), SapService(db), actor);
        var before = (await operational.GetOperationalAsync(original.PublicId))!;
        Assert.Equal(attempt.PublicId, before.SapRecovery!.AttemptId); Assert.Null(before.SapRecovery.ResolvedAt);
        var queued = await RecoveryService(db, actor).QueueSapRecoveryAsync(original.PublicId, RecoveryRequest(attempt.PublicId));
        Assert.NotNull(queued);
        var queue = new ExecutionQueueService(db);
        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));
        var service = SapService(db);
        var dispatcher = new ExecutionQueueJobDispatcher([new AccessImpactQueueJobHandler(service, null!, null!, null!, null!, null!, null!, observation: service)],
            new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var result = await dispatcher.ProcessAsync(claimed, new SapSqlRuntime(fixture, claimed.Id), default);
        Assert.True(result.Success, result.ErrorMessage); Assert.Contains("SapRoleRecovery", result.ResultJson);
        // Caída después del commit de resolución, antes del cierre de cola: reutiliza el registro.
        var replay = await service.ObserveAsync(claimed.Id, "worker-prueba");
        Assert.Equal("Verified", replay.Status); Assert.Equal("SapRoleRecovery", replay.Mode);
        await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "worker-prueba", result);
        db.ChangeTracker.Clear();
        Assert.Equal(savedHistory, JsonSerializer.Serialize(await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId)));
        var resolved = await db.Set<SapRoleWriteAttempt>().SingleAsync();
        Assert.NotNull(resolved.ResolvedAt); Assert.Equal(claimed.Id, resolved.RecoveryExecutionQueueItemId);
        Assert.Contains("Z_AJENO", resolved.ResolutionJson); Assert.DoesNotContain("Z_OBJETIVO", resolved.ResolutionJson);
        Assert.Contains(actor.SysUserPublicId!.Value.ToString(), resolved.ResolutionJson);
        var after = (await operational.GetOperationalAsync(original.PublicId))!;
        Assert.Equal(resolved.ResolvedAt, after.SapRecovery!.ResolvedAt);
        Assert.Equal("Failed", after.Status); Assert.False(string.IsNullOrWhiteSpace(after.RetryBlockReason));
        var audit = Assert.Single(await db.AuditLogs.Where(x => x.Action == "SapRoleOutcomeResolved").ToListAsync());
        Assert.StartsWith("Se resolvió el bloqueo SAP", audit.Message); Assert.Equal("SATAxis.Worker", audit.Source);
        Assert.Equal(1, target.Attempts);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(seed.QueueId));
        // La lectura corriente no altera la huella por su fecha; una nueva tarea conserva gobierno y exclusión.
        target.RestoreTarget();
        var next = await AddSapTaskAsync(db, seed, "Revoke");
        // El auxiliar de este fixture sigue simulando pérdida de respuesta, por lo tanto envía pero vuelve a bloquear.
        Assert.Equal("Failed", (await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(next.TaskId, Request(next)))!.Status);
        Assert.Equal(2, target.Attempts);
        Assert.Equal(2, await db.Set<SapRoleWriteAttempt>().CountAsync());
        Assert.Single(await db.Set<SapRoleWriteAttempt>().Where(x => x.ResolvedAt == null).ToListAsync());
    }

    [Fact]
    public async Task SapRecoveryHttpRequiresOperationalRoleAndQueuesWithoutWriting()
    {
        var actor = new SapRecoveryActor(Guid.NewGuid());
        await using var fixture = new PartialUpdateSqlFixture { ConfigureServices = services =>
        {
            services.AddScoped<IAccessRemediationObservationService>(provider => RecoveryService(provider.GetRequiredService<SataxisDbContext>(), actor));
            services.AddScoped<SATAxis.Application.Notifications.IUserNotificationCenterService>(provider =>
                new SATAxis.Infrastructure.Operations.UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), actor));
        } };
        await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var user = new SysUser { PublicId = actor.SysUserPublicId!.Value, Username = actor.Username, IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Remediador", IsActive = true };
        db.Add(user); db.Add(role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var task = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        var attempt = await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleAsync();
        await fixture.StartAsync(_ => new AccessRemediationTasksController(null!, null!, null!));
        var route = $"/api/accessremediationtasks/{task.PublicId}/saprecovery";
        var request = RecoveryRequest(attempt.PublicId);
        fixture.SetRole(SysRoleCodes.ReadOnlyUser);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(request)));
        fixture.SetRole(SysRoleCodes.Remediator);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route,
            JsonSerializer.Serialize(request with { RemoteExecutionFinished = false })));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route,
            JsonSerializer.Serialize(request with { EvidenceReference = "" })));
        Assert.True(await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(request)) == HttpStatusCode.OK, fixture.LastResponseBody);
        var job = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.RequestSource == "SapRoleRecovery");
        Assert.Equal(ExecutionQueueTypes.AccessRemediationObservation, job.JobType);
        Assert.StartsWith("Se solicitó la recuperación", (await db.AuditLogs.SingleAsync(x => x.Action == "RemediationSapRecoveryQueued")).Message);
        Assert.Equal("Queued", job.Status); Assert.Equal(1, target.Attempts);
        Assert.Null((await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleAsync()).ResolvedAt);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(request)));
    }

    [Theory]
    [InlineData("noConfirmation")]
    [InlineData("noReference")]
    [InlineData("wrongAttempt")]
    [InlineData("inactiveActor")]
    public async Task SapRecoveryRequiresExplicitRecordedConfirmation(string failure)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var actor = await AddSapRecoveryActorAsync(db);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var attempt = await db.Set<SapRoleWriteAttempt>().SingleAsync();
        var request = RecoveryRequest(attempt.PublicId);
        if (failure == "noConfirmation") request = request with { RemoteExecutionFinished = false };
        if (failure == "noReference") request = request with { EvidenceReference = " " };
        if (failure == "wrongAttempt") request = request with { AttemptId = Guid.NewGuid() };
        if (failure == "inactiveActor") { (await db.SysUsers.SingleAsync()).IsActive = false; await db.SaveChangesAsync(); }
        Assert.NotNull(await Record.ExceptionAsync(() => RecoveryService(db, actor).QueueSapRecoveryAsync(task.PublicId, request)));
        Assert.Null(attempt.ResolvedAt); Assert.Equal(1, target.Attempts);
        Assert.Equal(1, await db.ExecutionQueueItems.CountAsync());
    }

    [Theory]
    [InlineData("expiredLease")]
    [InlineData("inactiveActor")]
    [InlineData("connectionChanged")]
    [InlineData("identityChanged")]
    [InlineData("incompleteRead")]
    [InlineData("accountBusy")]
    public async Task SapRecoveryRetainsBlockWhenAuthorityOrReadIsInvalid(string failure)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var claimed = await QueueAndClaimSapRecoveryAsync(db, seed);
        if (failure == "expiredLease")
            await db.ExecutionQueueItems.Where(x => x.Id == claimed.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(-1)));
        if (failure == "inactiveActor") await db.SysUsers.ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, false));
        if (failure == "connectionChanged") await db.TechnicalConnections.ExecuteUpdateAsync(x => x.SetProperty(p => p.Type, TechnicalConnectionTypes.SqlServer));
        if (failure == "identityChanged") await db.Accounts.Where(x => x.Id == seed.AccountId).ExecuteUpdateAsync(x => x.SetProperty(p => p.IdentityRevision, Guid.NewGuid()));
        if (failure == "incompleteRead") target.FailRead();
        await using var gate = failure == "accountBusy" ? await SapRoleWriteLock.TryAcquireAsync(db, "001", "ZSAXRFC01", default) : null;
        Assert.NotNull(await Record.ExceptionAsync(() => SapService(db).ObserveAsync(claimed.Id, "worker-prueba")));
        Assert.Null((await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleAsync()).ResolvedAt);
        Assert.Equal(1, target.Attempts);
    }

    [Fact]
    public async Task SapRecoveryContinuesAfterAuthorizedConfigurationMaintenance()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var claimed = await QueueAndClaimSapRecoveryAsync(db, seed);
        await db.Connectors.ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountSourceRevision, Guid.NewGuid()));
        await db.TechnicalConnections.ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountSourceRevision, Guid.NewGuid()));
        Assert.Equal("Verified", (await SapService(db).ObserveAsync(claimed.Id, "worker-prueba")).Status);
        Assert.NotNull((await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleAsync()).ResolvedAt);
        Assert.Equal("Failed", (await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId)).Status);
        Assert.Equal(1, target.Attempts);
    }

    [Fact]
    public async Task SapOrdinaryObservationDoesNotReleaseUncertainWrite()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = seed.AccessId, OperationType = "Query", ExecutionMode = "InheritConnector" });
        await db.SaveChangesAsync();
        await RecoveryService(db, await AddSapRecoveryActorAsync(db)).QueueAsync(task.PublicId, "Consultar roles sin resolver el envío");
        var queue = new ExecutionQueueService(db);
        var claimed = (await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)))!;
        var result = await SapService(db).ObserveAsync(claimed.Id, "worker-prueba");
        Assert.True(result.Status == "Verified", JsonSerializer.Serialize(result)); Assert.Equal("ObservationOnly", result.Mode);
        Assert.Null((await db.Set<SapRoleWriteAttempt>().SingleAsync()).ResolvedAt);
        Assert.Equal(1, target.Attempts);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("lease")]
    [InlineData("identity")]
    [InlineData("configuration")]
    [InlineData("actor")]
    [InlineData("cancel")]
    [InlineData("pause")]
    public async Task SapRecoveryReadAllowsHeartbeatAndRejectsChangedAuthority(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var claimed = await QueueAndClaimSapRecoveryAsync(db, seed);
        target.HoldRead();
        var running = SapService(db).ObserveAsync(claimed.Id, "worker-prueba");
        try
        {
            await target.WaitUntilEnteredAsync();
            await using var check = fixture.CreateContext();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await new SapSqlRuntime(fixture, claimed.Id).UpdateProgressAsync(45, 0, 1, "Lectura SAP en curso", deadline.Token);
            await check.ExecutionQueueItems.Where(x => x.Id == claimed.Id).ExecuteUpdateAsync(x => x
                .SetProperty(p => p.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10))
                .SetProperty(p => p.Attempts, p => p.Attempts + (change == "lease" ? 1 : 0)), deadline.Token);
            if (change == "identity") await check.Accounts.Where(x => x.Id == seed.AccountId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.IdentityRevision, Guid.NewGuid()), deadline.Token);
            if (change == "configuration") await check.Connectors.ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountSourceRevision, Guid.NewGuid()), deadline.Token);
            if (change == "actor") await check.SysUsers.ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, false), deadline.Token);
            if (change is "cancel" or "pause") await check.ExecutionQueueItems.Where(x => x.Id == claimed.Id).ExecuteUpdateAsync(x => x
                .SetProperty(p => p.CancelRequested, change == "cancel").SetProperty(p => p.PauseRequested, change == "pause"), deadline.Token);
            await using var competing = await SapRoleWriteLock.TryAcquireAsync(check, "001", "ZSAXRFC01", deadline.Token);
            Assert.Null(competing);
        }
        finally { target.Release(); }
        if (change == "lease") await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => running);
        else if (change is "cancel" or "pause") await Assert.ThrowsAsync<SataxisExecutionException>(() => running);
        else if (change != "none") await Assert.ThrowsAsync<InvalidOperationException>(() => running);
        else Assert.Equal("Verified", (await running).Status);
        Assert.Equal(change == "none", (await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleAsync()).ResolvedAt.HasValue);
        Assert.Equal(1, target.Attempts);
    }

    private static async Task<Seed> PrepareSapUncertainAsync(PartialUpdateSqlFixture fixture, SapTarget target)
    {
        var seed = await ConfigureSapTaskAsync(fixture, target, false, "sapwritecrash");
        await using var db = fixture.CreateContext();
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.Equal("Failed", result!.Status); Assert.Equal(1, target.Attempts);
        await db.ExecutionQueueItems.Where(x => x.Id == seed.QueueId).ExecuteUpdateAsync(x => x
            .SetProperty(p => p.Status, ExecutionQueueStatuses.Failed).SetProperty(p => p.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(p => p.LockedByWorkerName, ""));
        return seed;
    }

    [Fact]
    public async Task SapRecoveryRollsBackResolutionWhenAuditCannotBeStored()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var claimed = await QueueAndClaimSapRecoveryAsync(db, seed);
        // Falla SQL real al insertar únicamente la auditoría de resolución, después de guardar el intento.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE sataxis.AuditLog ADD CONSTRAINT CK_TestRejectSapResolution CHECK (Action <> N'SapRoleOutcomeResolved')");
        await Assert.ThrowsAsync<DbUpdateException>(() => SapService(db).ObserveAsync(claimed.Id, "worker-prueba"));
        await using var check = fixture.CreateContext();
        Assert.Null((await check.Set<SapRoleWriteAttempt>().SingleAsync()).ResolvedAt);
        Assert.False(await check.AuditLogs.AnyAsync(x => x.Action == "SapRoleOutcomeResolved"));
        Assert.Equal("Failed", (await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
        Assert.Equal(1, target.Attempts);
    }

    private static SapRoleRecoveryRequest RecoveryRequest(Guid id) => new(id, true,
        "Se comprobó la finalización de la llamada anterior", "Prueba aislada: el proceso auxiliar terminó");
    private static AccessRemediationObservationService RecoveryService(SataxisDbContext db, SapRecoveryActor actor) =>
        new(db, new ExecutionQueueService(db), PartialUpdateSqlFixture.Audit(db), actor);
    private static async Task<SapRecoveryActor> AddSapRecoveryActorAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "sap-recovery", DisplayName = "Operador de prueba SAP", IsActive = true };
        db.Add(user); await db.SaveChangesAsync(); return new(user.PublicId);
    }
    private static async Task<ExecutionQueueItemDto> QueueAndClaimSapRecoveryAsync(SataxisDbContext db, Seed seed)
    {
        var actor = await AddSapRecoveryActorAsync(db);
        var task = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        var attempt = await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleAsync();
        await RecoveryService(db, actor).QueueSapRecoveryAsync(task.PublicId, RecoveryRequest(attempt.PublicId));
        return (await new ExecutionQueueService(db).ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)))!;
    }
    private sealed class SapRecoveryActor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "sap-recovery";
        public IReadOnlyList<string> Roles => [SysRoleCodes.Remediator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SAP aislada";
        public string CorrelationId => "sap-recovery";
        public string RequestPath => "/api/accessremediationtasks";
        public string HttpMethod => "POST";
    }
}
