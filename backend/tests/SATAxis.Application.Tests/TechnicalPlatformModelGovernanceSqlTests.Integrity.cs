using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedPlatformCreationDoesNotLeaveADraftSnapshotOrTask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, _, _) = await SeedAsync(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, requester, new FailingAfterAudit(PartialUpdateSqlFixture.Audit(db)))
            .CreateAsync(new("FALLO", "Alta", "Application", "", "Medium", null, null, null, "Production", "Active")));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.TechnicalPlatforms.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Empty(await verify.AuditLogs.ToArrayAsync());
    }
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task RejectedPlatformCreationRemainsAnUnusableVersionedCreate(bool changeDraftAfterApproval)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _) = await SeedAsync(db);
        db.Add(Policy("Create", approver));
        await db.SaveChangesAsync();
        var model = Service(db, requester);
        var result = Assert.IsType<TechnicalPlatformResponse>((await model.CreateAsync(new("ALTA", "Alta pendiente", "Application", "Conservar", "Medium", null, null, null, "Development", "Active", "Incorporar nueva Plataforma"))).Value);
        Assert.True(result.CreationPending); Assert.Equal("Inactive", result.Status);
        var lookups = new SATAxis.Infrastructure.Services.EnterpriseLookupService(db);
        Assert.DoesNotContain((await lookups.SearchByPublicIdsAsync("technicalplatforms", null, 1, 50)).Items, x => x.Id == result.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lookups.GetByPublicIdsAsync("technicalplatforms", [result.Id]));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.GovernedTask!.Id);
        var console = new TechnicalConnectionConsoleApplicationService(db, null!, PartialUpdateSqlFixture.Audit(db));
        var denied = await console.CreateAsync(JsonSerializer.SerializeToElement(new { code = "NO", name = "No utilizable", technicalPlatformId = result.Id }, Json));
        Assert.Equal(UseCaseHttpStatus.BadRequest, denied.Status); Assert.Empty(await db.TechnicalConnections.ToArrayAsync());
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .RejectAsync(task.PublicId, new("Rehacer definición"))).Status);
        db.ChangeTracker.Clear();
        var pending = await ReadAsync(db, result.Id);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(pending), Json)!.AsObject();
        node["name"] = "Alta corregida"; node["status"] = "Active";
        node["operationReason"] = "Corregir la definición rechazada";
        result = Assert.IsType<TechnicalPlatformResponse>((await model.SaveAsync(result.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!)).Value);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.GovernedTask!.Id);
        Assert.Equal("Create", task.OperationType);
        Assert.Equal("{}", (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).BeforeJson);
        await ApproveAsync(db, approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (changeDraftAfterApproval)
        {
            await using var other = fixture.CreateContext();
            var draft = await other.TechnicalPlatforms.SingleAsync(x => x.PublicId == result.Id);
            draft.Description = "Cambio fuera de la propuesta"; await other.SaveChangesAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
            Assert.True((await ReadAsync(db, result.Id)).CreationPending);
            Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
        }
        else
        {
            await model.ApplyByInternalTaskIdAsync(task.Id);
            var applied = await ReadAsync(db, result.Id);
            Assert.False(applied.CreationPending); Assert.Equal("Active", applied.Status); Assert.Equal("Alta corregida", applied.Name);
            await model.ApplyByInternalTaskIdAsync(task.Id);
            Assert.Equal(applied.RowVersion, (await ReadAsync(db, result.Id)).RowVersion);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PlatformApplicationRollsBackAuditFailureAndRejectsAnOwnerChangedAfterApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, platform, owner) = await SeedAsync(db);
        var before = await ReadAsync(db, platform.PublicId);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        node["technicalOwnerPersonId"] = owner.PublicId; node["name"] = "Nuevo nombre";
        node["operationReason"] = "Designar responsable de la Plataforma";
        var result = Assert.IsType<TechnicalPlatformResponse>((await Service(db, requester).SaveAsync(before.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!)).Value);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.GovernedTask!.Id);
        await ApproveAsync(db, approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var auditCount = await db.AuditLogs.CountAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, requester, new FailingAfterAudit(PartialUpdateSqlFixture.Audit(db))).ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            var preserved = await ReadAsync(verify, before.Id);
            Assert.Equal(before.RowVersion, preserved.RowVersion); Assert.Null(preserved.TechnicalOwnerPersonId); Assert.Equal("Original", preserved.Name);
            Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            var changed = await verify.Persons.SingleAsync(x => x.Id == owner.Id);
            changed.LastName = "Cambio concurrente"; await verify.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(db, requester).ApplyByInternalTaskIdAsync(task.Id));
        await using var final = fixture.CreateContext();
        Assert.Equal(before.RowVersion, (await ReadAsync(final, before.Id)).RowVersion);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task DeletionAfterModelApplicationUsesItsOwnCheckpointAndRechecksDependencies(bool addDependency)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, platform, _) = await SeedAsync(db);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(await ReadAsync(db, platform.PublicId)), Json)!.AsObject();
        node["description"] = "Conservar historia";
        node["operationReason"] = "Actualizar la descripción antes de retirar la Plataforma";
        var model = Service(db, requester);
        var result = Assert.IsType<TechnicalPlatformResponse>((await model.SaveAsync(platform.PublicId, node.Deserialize<PutTechnicalPlatformRequest>(Json)!)).Value);
        var edit = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.GovernedTask!.Id);
        await ApproveAsync(db, approver, edit); edit.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyByInternalTaskIdAsync(edit.Id); edit.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var lifecycle = Lifecycle(db, requester);
        var deleted = await lifecycle.DeleteTechnicalPlatformAsync(platform.PublicId,
            operationReason: "Retirar la Plataforma Técnica con historia conservada");
        Assert.True((int)deleted.Status < 400);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == "Delete");
        Assert.NotEqual(edit.Id, task.Id);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).ApplicationCheckpointJson);
        Assert.False((await db.TechnicalPlatforms.AsNoTracking().SingleAsync()).IsDeleted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.ApplyDeleteTechnicalPlatformByInternalIdAsync(platform.Id, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == "Delete");
        if (addDependency)
        {
            db.Add(new TechnicalConnection { Code = "DEPENDENCIA", Name = "Dependencia nueva", TechnicalPlatformId = platform.Id });
            await db.SaveChangesAsync();
        }
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await lifecycle.ApplyDeleteTechnicalPlatformByInternalIdAsync(platform.Id, task.Id);
        Assert.Equal(addDependency ? UseCaseHttpStatus.Conflict : UseCaseHttpStatus.Ok, applied.Status);
        await using var verify = fixture.CreateContext();
        var retained = await verify.TechnicalPlatforms.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(!addDependency, retained.IsDeleted); Assert.Equal("Conservar historia", retained.Description);
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        Assert.Equal(!addDependency, snapshot.AppliedAt.HasValue);
        if (!addDependency)
        {
            var version = retained.RowVersion.ToArray();
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeleteTechnicalPlatformByInternalIdAsync(platform.Id, task.Id)).Status);
            Assert.Equal(version, (await verify.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().SingleAsync()).RowVersion);
            Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == nameof(TechnicalPlatform)));
        }
    }

    private sealed class FailingAfterAudit(IAuditWriter inner) : IAuditWriter
    {
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            throw new InvalidOperationException("Fallo posterior a la auditoría para comprobar rollback.");
        }
    }
}
