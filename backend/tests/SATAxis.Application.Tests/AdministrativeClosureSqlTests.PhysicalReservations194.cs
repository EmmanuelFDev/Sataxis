using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AdministrativeClosureSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("NoWrite", false), InlineData("NoWrite", true)]
    [InlineData("RolledBack", false), InlineData("RolledBack", true)]
    [InlineData("Unknown", false), InlineData("Unknown", true)]
    [InlineData("Possible", false), InlineData("Possible", true)]
    [InlineData("Idempotent", false), InlineData("Idempotent", true)]
    [InlineData("UnknownKey", false), InlineData("UnknownKey", true)]
    [InlineData("ModelKey", false), InlineData("ModelKey", true)]
    [InlineData("PendingVerification", false), InlineData("PendingVerification", true)]
    [InlineData("AccountNoWrite", false), InlineData("AccountNoWrite", true)]
    [InlineData("AccountRolledBack", false), InlineData("AccountRolledBack", true)]
    [InlineData("AccountUnknown", false), InlineData("AccountUnknown", true)]
    [InlineData("AccountPossible", false), InlineData("AccountPossible", true)]
    public async Task AdministrativeClosureReservationEvent194KeepsPhysicalSafetyAndMatchesItsActualCapability(string evidence, bool nested)
    {
        var accountReservation=evidence.StartsWith("Account",StringComparison.Ordinal);
        if(accountReservation) evidence=evidence["Account".Length..];
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "cierre-reserva194" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        var task = new AccessRemediationTask { TaskNumber = "CIERRE194", Status = evidence == "PendingVerification" ? AccessRemediationStatuses.VerificationPending : AccessRemediationStatuses.Failed };
        db.AddRange(actor, role, task); await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        ExecutionQueueItem? parent = null;
        if (nested)
        {
            parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(Person),
                EntityId = 100, EntitySequence = 1, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow };
            db.Add(parent); await db.SaveChangesAsync();
            parent.ResultJson = OperationalRecoveryMetadata.Record("{\"modelApplied\":true}", new(1, parent.PublicId, actor.PublicId,
                DateTimeOffset.UtcNow, "Cambios habilitados, sin repetir accesos", parent.Status, true));
            parent.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
            await db.SaveChangesAsync();
        }
        var possible = evidence is "Possible" or "Idempotent";
        var retried = new AccessRetryEvidence(1, false, possible || evidence == "RolledBack", possible,
            evidence == "RolledBack" ? true : null) { IdempotentReplaySafe = evidence == "Idempotent" };
        var physical = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, ParentExecutionQueueItemId = parent?.Id,
            Status = ExecutionQueueStatuses.Failed, Attempts = 1, FinishedAt = DateTimeOffset.UtcNow,
            ErrorMessage = "Fallo conservado sin repetir el destino", ResultJson = evidence == "Unknown" ? "{}" : JsonSerializer.Serialize(new { externalMutationStarted = retried.ExternalMutationStarted, retryEvidence = retried }) };
        db.Add(physical); await db.SaveChangesAsync();
        var resource = new ExecutionQueueItemResource { ExecutionQueueItemId = physical.Id,
            ResourceKey = accountReservation ? "account:501" : evidence == "UnknownKey" ? "reserva-desconocida:501" : evidence == "ModelKey" ? "model-entity:Person:100" : "accounttechnicalconnection:501" };
        db.Add(resource); db.Add(new ExecutionQueueItemLog { ExecutionQueueItemId = physical.Id, Level = "Error", Message = physical.ErrorMessage, DetailsJson = physical.ResultJson });
        await db.SaveChangesAsync();
        var oldResourceVersion = resource.RowVersion.ToArray(); var oldTaskVersion = task.RowVersion.ToArray(); var oldResult = physical.ResultJson;
        var notices = await db.NotificationOccurrences.CountAsync(); var copies = await db.UserNotifications.CountAsync();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId), PartialUpdateSqlFixture.Audit(db));
        var selected = parent ?? physical; var dto = (await queue.GetAsync(selected.PublicId))!;
        var allowed = evidence is "NoWrite" or "RolledBack";
        Assert.Equal(allowed, dto.ActionCapabilities!.CanCloseAdministrative.Allowed);
        if (!allowed) Assert.NotEmpty(dto.ActionCapabilities.CanCloseAdministrative.BlockReason);
        var request = new CloseAdministrativeRequest(dto.RowVersion, dto.AdministrativeClosureScopeVersion, "Seguimiento revisado, reserva física conservada", true);
        if (allowed) Assert.NotNull((await queue.CloseAdministrativeAsync(selected.PublicId, request))!.AdministrativeClosure);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CloseAdministrativeAsync(selected.PublicId, request));
        db.ChangeTracker.Clear();
        var preserved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == physical.Id);
        Assert.Equal(ExecutionQueueStatuses.Failed, preserved.Status); Assert.Equal(1, preserved.Attempts);
        Assert.Equal(physical.ErrorMessage, preserved.ErrorMessage);
        foreach (var property in JsonDocument.Parse(oldResult).RootElement.EnumerateObject())
            Assert.Equal(property.Value.GetRawText(), JsonDocument.Parse(preserved.ResultJson).RootElement.GetProperty(property.Name).GetRawText());
        var reservation = await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resource.Id);
        Assert.False(reservation.IsDeleted); Assert.Equal(oldResourceVersion, reservation.RowVersion);
        Assert.Equal(oldTaskVersion, (await db.AccessRemediationTasks.SingleAsync()).RowVersion);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync()); Assert.Equal(copies, await db.UserNotifications.CountAsync());
        Assert.Equal(nested ? 2 : 1, await db.ExecutionQueueItems.CountAsync());
        Assert.True(await db.ExecutionQueueItemLogs.AnyAsync(x => x.ExecutionQueueItemId == physical.Id && x.Level == "Error" && x.DetailsJson == oldResult));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(ExecutionQueueTypes.AccessRemediationExecution, false), InlineData(ExecutionQueueTypes.AccessRemediationExecution, true)]
    [InlineData(ExecutionQueueTypes.GrantPermission, false), InlineData(ExecutionQueueTypes.GrantPermission, true)]
    [InlineData(ExecutionQueueTypes.RevokePermission, false), InlineData(ExecutionQueueTypes.RevokePermission, true)]
    public async Task KnownNoEffectReservationEvent194AllowsOptionalClosureAndKeepsItsPhysicalReservation(string jobType, bool close)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "cierre-opcional-reserva194" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        var task = new AccessRemediationTask { TaskNumber = "OPCIONAL194", Status = AccessRemediationStatuses.Failed };
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(Person),
            EntityId = 100, EntitySequence = 1, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow };
        db.AddRange(actor, role, task, root); await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var failed = new ExecutionQueueItem { JobType = jobType, EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed, Attempts = 1,
            ErrorMessage = "No se envió la modificación", FinishedAt = DateTimeOffset.UtcNow,
            ResultJson = JsonSerializer.Serialize(new { externalMutationStarted = false, retryEvidence = new AccessRetryEvidence(1,false,false,false,null) }) };
        db.Add(failed); await db.SaveChangesAsync();
        var resource = new ExecutionQueueItemResource { ExecutionQueueItemId = failed.Id, ResourceKey = "accounttechnicalconnection:901" };
        db.Add(resource); await db.SaveChangesAsync();
        var originalResult = failed.ResultJson; var resourceVersion = resource.RowVersion.ToArray(); var taskVersion = task.RowVersion.ToArray();
        var notices = await db.NotificationOccurrences.CountAsync(); var copies = await db.UserNotifications.CountAsync();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId), PartialUpdateSqlFixture.Audit(db));
        var before = (await queue.GetAsync(root.PublicId))!; Assert.True(before.ActionCapabilities!.CanRecoverOperability.Allowed);
        var result = (await queue.RecoverOperabilityAsync(root.PublicId, new(before.RowVersion,"Continuar sin repetir accesos",true)
            { CloseFollowUp = close, ScopeVersion = before.AdministrativeClosureScopeVersion }))!;
        Assert.NotNull(result.OperationalRecovery); Assert.Equal(close,result.AdministrativeClosure is not null);
        Assert.Equal(!close,result.ActionCapabilities!.CanCloseAdministrative.Allowed);
        db.ChangeTracker.Clear();
        var preserved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == failed.Id);
        Assert.Equal(ExecutionQueueStatuses.Failed,preserved.Status); Assert.Equal(1,preserved.Attempts); Assert.Equal(failed.ErrorMessage,preserved.ErrorMessage);
        Assert.Equal(JsonDocument.Parse(originalResult).RootElement.GetProperty("retryEvidence").GetRawText(),
            JsonDocument.Parse(preserved.ResultJson).RootElement.GetProperty("retryEvidence").GetRawText());
        var reservation = await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync();
        Assert.False(reservation.IsDeleted); Assert.Equal(resourceVersion,reservation.RowVersion);
        Assert.Equal(taskVersion,(await db.AccessRemediationTasks.SingleAsync()).RowVersion);
        Assert.Equal(2,await db.ExecutionQueueItems.CountAsync()); Assert.Equal(1,await db.ExecutionQueueItems.SumAsync(x=>x.Attempts));
        Assert.Equal(notices,await db.NotificationOccurrences.CountAsync()); Assert.Equal(copies,await db.UserNotifications.CountAsync());
    }
}
