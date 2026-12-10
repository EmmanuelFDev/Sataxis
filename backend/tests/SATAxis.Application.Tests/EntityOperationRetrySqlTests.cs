using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;
using System.Text.Json;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class EntityOperationRetrySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerListReadsModelVariantsAndAuthoritativeCheckpointsWithoutPublishingTheirPayloads()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var commands = new[]
        {
            (nameof(OrganizationUnit), ExecutionQueueTypes.AccessModelReconciliation, (string?)null),
            (nameof(BusinessApplication), ExecutionQueueTypes.AccessModelReconciliation, BusinessApplicationManagementService.ModelVariant),
            (nameof(TechnicalRole), ExecutionQueueTypes.RoleModelApplication, TechnicalAccessModelService.ModelProposalVariant),
            (nameof(TechnicalPermission), ExecutionQueueTypes.PermissionModelApplication, TechnicalAccessModelService.ModelProposalVariant),
            (nameof(Position), ExecutionQueueTypes.PositionModelApplication, FormalOrganizationModelProposalVariants.Position),
        };
        foreach (var (type, jobType, variant) in commands)
        {
            var item = new ExecutionQueueItem { EntityType = type, EntityId = 777, JobType = jobType,
                OperationType = ExecutionOperationTypes.Activate, Status = ExecutionQueueStatuses.Running,
                PayloadJson = JsonSerializer.Serialize(new { operationVariant = variant, inputOnly = "entrada-no-publicable" }) };
            db.Add(item); await db.SaveChangesAsync();
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = item.Id, EntityType = type, EntityId = 777,
                ApplicationCheckpointJson = new PolicyActivationPopulationCheckpoint(type, 777, [101, 102]).Write("{}") });
            await db.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        var page = await new ExecutionQueueService(db).ListAsync(new PagedRequest(1, 20));
        Assert.Equal(commands.Length, page.Total);
        Assert.All(page.Items, item =>
        {
            Assert.Equal("{}", item.PayloadJson);
            Assert.DoesNotContain("entrada-no-publicable", JsonSerializer.Serialize(item));
            var checkpoint = PolicyActivationPopulationCheckpoint.Read(item.ResultJson);
            Assert.NotNull(checkpoint);
            Assert.Equal(new long[] { 101, 102 }, checkpoint.PersonIds);
        });
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"operationVariant\":7}")]
    [InlineData("{\"operationVariant\":\"desconocida\"}")]
    [InlineData("{json inválido")]
    public void IncompleteModelPayloadNeverAuthorizesPopulationReconciliation(string json)
    {
        Assert.False(ModelPopulationReconciliationCheckpointService.Handles(new ExecutionQueueItem
        {
            EntityType = nameof(OrganizationUnit), JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Activate, PayloadJson = json,
        }));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EntityRetrySelectsRealDescendantsBeyondOnePageAndPreservesUncertainHistoryAndSchedules()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root) = await SeedAsync(db);
        var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Completed };
        db.Add(parent); await db.SaveChangesAsync();
        var safe = new List<ExecutionQueueItem>();
        for (var i = 0; i < 205; i++) safe.Add(await FailedAsync(db, parent.Id, "SAFE-" + i));
        var uncertain = await FailedAsync(db, parent.Id, "UNCERTAIN", true);
        var historical = await FailedAsync(db, parent.Id, "HISTORICAL");
        var replacement = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = historical.EntityId, Status = ExecutionQueueStatuses.Completed };
        var foreign = await FailedAsync(db, null, "OTHER-ROOT"); foreign.CorrelationId = root.CorrelationId;
        var future = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Scheduled, AvailableAt = DateTimeOffset.UtcNow.AddDays(1) };
        db.AddRange(replacement, future); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var plan = (await queue.GetDescendantRetryPlanAsync(root.PublicId))!;
        Assert.Equal(207, plan.FailedCount); Assert.Equal(205, plan.Targets.Count); Assert.Equal(2, plan.BlockedCount);
        Assert.DoesNotContain(plan.Targets, x => x.Id == uncertain.PublicId || x.Id == historical.PublicId || x.Id == foreign.PublicId);
        var request = new RetryExecutionQueueDescendantsRequest(plan.RootRowVersion, plan.Targets, "Se restauró la conexión de prueba");
        var result = (await queue.RetryDescendantsAsync(root.PublicId, request))!;
        Assert.Equal(205, result.Accepted); Assert.Equal(0, result.Skipped);
        await using var verified = fixture.CreateContext();
        var safeIds = safe.Select(x => x.Id).ToArray();
        Assert.Equal(205, await verified.ExecutionQueueItems.CountAsync(x => safeIds.Contains(x.Id) && x.Status == ExecutionQueueStatuses.Retry));
        foreach (var item in new[] { uncertain, historical, foreign })
            Assert.Equal(ExecutionQueueStatuses.Failed, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == future.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == replacement.Id)).Status);
        Assert.Contains("externalMutationStarted", (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == safe[0].Id)).ResultJson);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.RetryDescendantsAsync(root.PublicId, request));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EntityRetryRejectsStaleSelectionForeignWorkAndMissingAuthorityBeforeDispatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, root) = await SeedAsync(db);
        var child = await FailedAsync(db, root.Id, "VERSION");
        var foreign = await FailedAsync(db, null, "FOREIGN");
        var resolved = await FailedAsync(db, root.Id, "RESOLVED", true);
        resolved.ResultJson = ExternalOutcomeRecoveryMetadata.Record(resolved.ResultJson,
            new(1, resolved.PublicId, Guid.NewGuid(), actor.Id, DateTimeOffset.UtcNow, "destino-confirmado", false,
                "Se consultó y resolvió la reserva", "La llamada SQL anterior terminó y se conservó su evidencia"));
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, actor);
        var plan = (await queue.GetDescendantRetryPlanAsync(root.PublicId))!;
        Assert.DoesNotContain(plan.Targets, x => x.Id == resolved.PublicId);
        Assert.Contains(plan.BlockReasons, x => x.Contains("reserva externa ya resuelta", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.RetryDescendantsAsync(root.PublicId,
            new(plan.RootRowVersion, [new(foreign.PublicId, Convert.ToBase64String(foreign.RowVersion))], "No incluir un trabajo ajeno")));
        await using (var second = fixture.CreateContext())
            await second.ExecutionQueueItems.Where(x => x.Id == child.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.ProgressMessage, "Cambio concurrente"));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.RetryDescendantsAsync(root.PublicId,
            new(plan.RootRowVersion, plan.Targets, "No repetir una selección antigua")));
        var readOnly = new ExecutionQueueService(db, actor with { ReadOnly = true });
        Assert.Empty((await readOnly.GetDescendantRetryPlanAsync(root.PublicId))!.Targets);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => readOnly.RetryDescendantsAsync(root.PublicId,
            new(plan.RootRowVersion, plan.Targets, "No conceder permisos por la pantalla")));
        await using var verified = fixture.CreateContext();
        Assert.All(await verified.ExecutionQueueItems.Where(x => x.Id != root.Id).ToListAsync(), x => Assert.Equal(ExecutionQueueStatuses.Failed, x.Status));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EntityRetryKeepsAnotherWorkersHeartbeatAndProgressAvailableDuringItsTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, root) = await SeedAsync(db);
        var failed = await FailedAsync(db, root.Id, "HEARTBEAT");
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        await db.SaveChangesAsync();
        var running = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id,
            Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "Worker-independiente", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5) };
        var queued = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Queued };
        var completed = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Completed };
        db.AddRange(running, queued, completed); await db.SaveChangesAsync();
        var queuedVersion = queued.RowVersion.ToArray();
        var completedVersion = completed.RowVersion.ToArray();
        var audit = new HeartbeatAudit(async ct => {
            Assert.NotNull(db.Database.CurrentTransaction);
            await using var second = fixture.CreateContext();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await second.ExecutionQueueItems.Where(x => x.Id == running.Id).ExecuteUpdateAsync(
                x => x.SetProperty(i => i.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(i => i.ProgressPercent, 47), deadline.Token));
        });
        var queue = new ExecutionQueueService(db, actor, audit);
        var plan = (await queue.GetDescendantRetryPlanAsync(root.PublicId))!;
        Assert.Equal(failed.PublicId, Assert.Single(plan.Targets).Id);
        foreach (var emptyReason in new[] { "", " \t " })
            await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => queue.RetryDescendantsAsync(root.PublicId,
                new(plan.RootRowVersion, plan.Targets, emptyReason)));
        // Un cliente no puede incluir un trabajo activo aunque falsifique la selección.
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.RetryDescendantsAsync(root.PublicId,
            new(plan.RootRowVersion, [new(running.PublicId, Convert.ToBase64String(running.RowVersion))], "No reintentar un trabajo en ejecución")));
        Assert.Equal(0, audit.Calls);
        Assert.Equal(1, (await queue.RetryDescendantsAsync(root.PublicId,
            new(plan.RootRowVersion, plan.Targets, " R ")))!.Accepted);
        Assert.Equal(1, audit.Calls);
        await using var verified = fixture.CreateContext();
        var active = await verified.ExecutionQueueItems.SingleAsync(x => x.Id == running.Id);
        Assert.Equal(47, active.ProgressPercent);
        Assert.Equal(ExecutionQueueStatuses.Running, active.Status);
        Assert.Equal(running.LockedByWorkerName, active.LockedByWorkerName);
        Assert.Equal(running.LockedUntil, active.LockedUntil);
        var pending = await verified.ExecutionQueueItems.SingleAsync(x => x.Id == queued.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, pending.Status);
        Assert.Equal(queuedVersion, pending.RowVersion);
        var finished = await verified.ExecutionQueueItems.SingleAsync(x => x.Id == completed.Id);
        Assert.Equal(ExecutionQueueStatuses.Completed, finished.Status);
        Assert.Equal(completedVersion, finished.RowVersion);
        Assert.Equal(ExecutionQueueStatuses.Retry, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == failed.Id)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualRootRetryPersistsItsShortReasonEvenWhenInformationLogsAreDisabled()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root) = await SeedAsync(db);
        root.Status = ExecutionQueueStatuses.Failed;
        root.PayloadJson = "{\"requiredApprovalCount\":0}";
        db.Add(new SystemParameter { Key = "ExecutionQueueItemLogLevel", Value = "Error" });
        await db.SaveChangesAsync();
        var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
        var queue = new ExecutionQueueService(db, actor, audit);
        Assert.Equal(1, (await queue.ExecuteBulkActionAsync(new([root.PublicId], "retry", " R "))).AffectedCount);
        await using var verified = fixture.CreateContext();
        Assert.Equal(ExecutionQueueStatuses.Retry, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).Status);
        var entry = await verified.Set<AuditLog>().SingleAsync(x => x.Action == "ExecutionQueueManualRetried" && x.TargetEntityPublicId == root.PublicId);
        Assert.Equal("R", entry.Justification);
        Assert.Equal(actor.Id, entry.SysUserPublicId);
        Assert.False(await verified.ExecutionQueueItemLogs.AnyAsync(x => x.ExecutionQueueItemId == root.Id && x.Level == "Information"));
    }

    private static async Task<(Actor Actor, ExecutionQueueItem Root)> SeedAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "entity-context-admin" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(OrganizationUnit), EntityId = 777, EntitySequence = 1,
            Status = ExecutionQueueStatuses.Completed, CorrelationId = "misma-correlacion-no-es-autoridad", FinishedAt = DateTimeOffset.UtcNow };
        db.Add(root); await db.SaveChangesAsync(); return (new(user.PublicId), root);
    }

    private static async Task<ExecutionQueueItem> FailedAsync(SataxisDbContext db, long? parentId, string number, bool uncertain = false)
    {
        var json = uncertain ? "{\"externalMutationStarted\":true}" : "{\"externalMutationStarted\":false}";
        var task = new AccessRemediationTask { TaskNumber = number, Status = AccessRemediationStatuses.Failed, ResultSummary = json, IsAutomatic = true };
        db.Add(task); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, ParentExecutionQueueItemId = parentId,
            Status = ExecutionQueueStatuses.Failed, ResultJson = json, PayloadJson = "{}", Attempts = 1, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(item); await db.SaveChangesAsync(); return item;
    }

    private sealed record Actor(Guid Id, bool ReadOnly = false) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id;
        public string Username => "entity-context-admin";
        public IReadOnlyList<string> Roles => ReadOnly ? [SysRoleCodes.ReadOnlyUser] : [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Pruebas de operación contextual";
        public string CorrelationId => "entity-context-test"; public string RequestPath => ""; public string HttpMethod => "";
    }

    private sealed class HeartbeatAudit(Func<CancellationToken, Task> heartbeat) : IAuditWriter
    {
        public int Calls { get; private set; }
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null, string? severity = null,
            string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        { Calls++; await heartbeat(cancellationToken); }
    }
}
