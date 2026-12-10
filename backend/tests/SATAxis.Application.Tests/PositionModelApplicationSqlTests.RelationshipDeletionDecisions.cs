using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(PositionLaborRole), false), InlineData(nameof(PositionLaborRole), true)]
    [InlineData(nameof(OrganizationUnitPositionLaborRole), false), InlineData(nameof(OrganizationUnitPositionLaborRole), true)]
    [InlineData(nameof(OrganizationUnitPosition), false), InlineData(nameof(OrganizationUnitPosition), true)]
    public async Task FormalRelationshipDeletionNotifiesAndWaitsForTheExactRelationPolicy(string entityType, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); var (requester, approver) = await ActorsAsync(db);
        var scope = ModelBusinessActionScopes.Resolve(new(entityType, ExecutionOperationTypes.Delete));
        db.Add(Policy(scope.EntityType, scope.OperationType, approver)); await db.SaveChangesAsync();
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new Actor(requester)), new AccessImpactPopulationQuery(db), null!);
        var pairs = new OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new Actor(requester)), relationships);
        var pair = seed.Pairs[0];
        var id = entityType == nameof(PositionLaborRole) ? (await db.PositionLaborRoles.SingleAsync()).Id
            : entityType == nameof(OrganizationUnitPositionLaborRole)
                ? (await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == pair.Id)).Id : pair.Id;
        async Task<UseCaseResponse> Request(string? reason) => entityType == nameof(PositionLaborRole)
            ? await relationships.DeletePositionLaborRoleByInternalIdAsync(id, operationReason: reason)
            : entityType == nameof(OrganizationUnitPositionLaborRole)
                ? await relationships.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(id, operationReason: reason)
                : await pairs.DeleteAsync(pair.PublicId, operationReason: reason);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => Request(null));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var requested = await Request("La función dejó de corresponder");
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(entityType, task.EntityType);
        using (var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson))
            Assert.Equal("La función dejó de corresponder", payload.RootElement.GetProperty("reason").GetString());
        Assert.Equal(id, task.EntityId); Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        async Task Apply()
        {
            if (entityType == nameof(PositionLaborRole)) await relationships.ApplyDeletePositionLaborRoleByInternalIdAsync(id, task.Id);
            else if (entityType == nameof(OrganizationUnitPositionLaborRole)) await relationships.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(id, task.Id);
            else Assert.Equal(UseCaseHttpStatus.Ok, (await pairs.ApplyDeleteByInternalIdAsync(id, task.Id)).Status);
        }
        async Task<bool> Exists()
        {
            await using var verify = fixture.CreateContext();
            return entityType == nameof(PositionLaborRole) ? await verify.PositionLaborRoles.AnyAsync(x => x.Id == id)
                : entityType == nameof(OrganizationUnitPositionLaborRole) ? await verify.OrganizationUnitPositionLaborRoles.AnyAsync(x => x.Id == id)
                    : await verify.OrganizationUnitPositions.AnyAsync(x => x.Id == id);
        }
        await RunAsync(db, task); await Assert.ThrowsAsync<InvalidOperationException>(Apply); Assert.True(await Exists());
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId)
            : await decisions.RejectAsync(task.PublicId, new("Conservar la relación"))).Status);
        await RunAsync(db, task);
        if (approve) await Apply(); else await Assert.ThrowsAsync<InvalidOperationException>(Apply);
        Assert.Equal(!approve, await Exists());
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog" && notice.SourceId == task.PublicId));
        if (approve)
        {
            await Apply(); Assert.False(await Exists());
            await new SATAxis.Infrastructure.Services.ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(task.Id, "worker-posicion", new(true));
        }
        await using var final = fixture.CreateContext();
        Assert.Equal(approve, (await final.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await final.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entityType));
        var facts = await final.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog" && notice.SourceId == task.PublicId).ToArrayAsync();
        Assert.Equal(approve ? 1 : 0, facts.Length);
        if (approve)
        {
            var copy = Assert.Single(await final.UserNotifications.Where(copy => copy.NotificationOccurrenceId == facts[0].Id).ToArrayAsync());
            Assert.Equal(requester.Id, copy.RecipientSysUserId);
            Assert.DoesNotContain("La función dejó de corresponder", facts[0].Summary);
        }
        if (approve)
            Assert.Equal("La función dejó de corresponder", (await final.AuditLogs.SingleAsync(x => x.Action == "Delete" && x.TargetEntityType == entityType)).Justification);
        Assert.False((await final.Positions.SingleAsync()).IsDeleted); Assert.False((await final.LaborRoles.SingleAsync(x => x.Id == seed.Roles[0].Id)).IsDeleted);
        if (approve)
        {
            Assert.Equal(1, await final.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entityType));
        }
    }
}
