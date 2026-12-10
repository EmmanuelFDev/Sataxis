using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PlatformEvent194WaitsForApplicationAndKeepsBothOwnersWithoutPrivateFields(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var (requester, approver, platform, oldOwner) = await SeedAsync(setup);
        var nextOwner = await setup.Persons.SingleAsync(x => x.EmployeeNumber == "RESP2");
        var oldUser = new SysUser { Username = "responsable-anterior", Email = "anterior@example.invalid", PersonId = oldOwner.Id, IsActive = true };
        var nextUser = new SysUser { Username = "responsable-nuevo", Email = "nuevo@example.invalid", PersonId = nextOwner.Id, IsActive = true };
        var adminRole = await setup.SysRoles.SingleAsync();
        platform.TechnicalOwnerPersonId = oldOwner.Id;
        setup.AddRange(oldUser, nextUser); await setup.SaveChangesAsync();
        setup.AddRange(new SysUserRole { SysUserId = oldUser.Id, SysRoleId = adminRole.Id }, new SysUserRole { SysUserId = nextUser.Id, SysRoleId = adminRole.Id });
        if (!governed)
        {
            setup.ActionGovernancePolicies.RemoveRange(await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(TechnicalPlatform)).ToArrayAsync());
            await setup.SaveChangesAsync();
            await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(TechnicalPlatform));
        }
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var service = Service(db, requester);
        var before = await ReadAsync(db, platform.PublicId);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        node["technicalOwnerPersonId"] = nextOwner.PublicId;
        node["description"] = "Descripción privada del cambio";
        node["operationReason"] = "Motivo privado del cambio";
        var request = node.Deserialize<PutTechnicalPlatformRequest>(Json)!;
        var result = governed ? await service.SaveAsync(platform.PublicId, request)
            : await service.SaveLocalAsync(platform.PublicId, request, Guid.NewGuid(), default);
        var saved = Assert.IsType<TechnicalPlatformResponse>(result.Value);
        if (governed)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.GovernedTask!.Id);
            await ApproveAsync(db, approver, task);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await service.ApplyByInternalTaskIdAsync(task.Id); await service.ApplyByInternalTaskIdAsync(task.Id);
            task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        else Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == platform.PublicId).ToArrayAsync());
        Assert.DoesNotContain("privad", fact.Summary, StringComparison.OrdinalIgnoreCase);
        var copies = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync();
        Assert.Equal(3, copies.Length);
        Assert.Contains(copies, x => x.RecipientSysUserId == oldUser.Id && x.ReceiptReason.Contains("anterior"));
        Assert.Contains(copies, x => x.RecipientSysUserId == nextUser.Id && x.ReceiptReason.Contains("Nuevo responsable"));
        var own = Assert.Single(copies.Where(x => x.RecipientSysUserId == requester.Id));
        own.IsRead = true; own.IsArchived = true; await db.SaveChangesAsync();
        var current = await ReadAsync(db, platform.PublicId);
        await service.SaveAsync(platform.PublicId, PutTechnicalPlatformRequest.From(current));
        Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == platform.PublicId).ToArrayAsync());
        Assert.True(own.IsRead); Assert.True(own.IsArchived);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.SourceType == "Model" && x.Kind == "ProcessResult");
    }
}
