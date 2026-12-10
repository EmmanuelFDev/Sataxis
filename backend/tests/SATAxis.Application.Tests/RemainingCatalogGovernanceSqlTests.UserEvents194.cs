using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task UserCatalogFactsAggregateTheDefinitionAndKeepAuthenticationPrivate(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(seed);
        if (!queued)
        {
            foreach (var policy in await seed.ActionGovernancePolicies.Where(row => row.EntityType == nameof(SysUser)).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
            await seed.SaveChangesAsync();
        }
        var role = new SysRole { Code = "AVISO-ROL", Name = "Rol privado del Usuario", IsActive = true };
        seed.Add(role); await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var users = Users(db, requester);
        SysUserSecurityAssignmentService Mutation() => queued ? users : Users(db, requester, local: true);
        const string password = "Clave-ficticia-del-aviso-194!";
        var creation = await Mutation().CreateSysUserAsync(new("aviso-usuario", "privado@example.invalid", "Perfil privado",
            SysUserTypes.Internal, true, null, password, password) { OperationReason = "Motivo privado" });
        Assert.True(creation.Status == OperationStatus.Success, creation.Error);
        await FinishUserNotice194Async(db, requester, approver, creation.Value!.GovernedTask);
        var first = await db.UserNotifications.SingleAsync(row => row.Occurrence.SourceType == "Catalog");
        first.IsRead = true; first.ReadAt = DateTimeOffset.UtcNow; first.IsArchived = true; await db.SaveChangesAsync();
        var current = (await users.GetSysUserAsync(creation.Value.Id))!;
        var update = await Mutation().UpdateSysUserAsync(current.Id, UserNoticePut194(current, false, "Otro perfil privado", [role.PublicId]));
        Assert.True(update.Status == OperationStatus.Success, update.Error);
        await FinishUserNotice194Async(db, requester, approver, update.Value!.GovernedTask);
        current = (await users.GetSysUserAsync(current.Id))!;
        var activation = await Mutation().UpdateSysUserAsync(current.Id, UserNoticePut194(current, true));
        Assert.True(activation.Status == OperationStatus.Success, activation.Error);
        await FinishUserNotice194Async(db, requester, approver, activation.Value!.GovernedTask);
        current = (await users.GetSysUserAsync(current.Id))!;
        var noop = await Mutation().UpdateSysUserAsync(current.Id, UserNoticePut194(current, true));
        Assert.True(noop.Status == OperationStatus.Success, noop.Error); Assert.Null(noop.Value!.GovernedTask);
        Assert.Equal(3, await db.NotificationOccurrences.CountAsync(row => row.SourceType == "Catalog"));
        var alias = await Mutation().SyncSysRolesAsync(current.Id, [], current.SysRoleCollectionVersion, operationReason: "Motivo privado");
        Assert.True(alias.Status == OperationStatus.Success, alias.Error);
        await FinishUserNotice194Async(db, requester, approver, alias.Value!.GovernedTask);
        Assert.Equal(4, await db.NotificationOccurrences.CountAsync(row => row.SourceType == "Catalog"));
        var deletion = await Mutation().DeleteSysUserAsync(current.Id, operationReason: "Baja privada");
        Assert.True((int)deletion.Status < 400);
        if (queued)
        {
            var task = await db.ExecutionQueueItems.OrderByDescending(row => row.Id).FirstAsync();
            await FinishUserTask194Async(db, requester, approver, task);
        }
        var facts = await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.ResourceType == nameof(SysUser)).ToArrayAsync();
        Assert.Equal(5, facts.Length);
        Assert.Equal(5, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            row => Assert.Equal(requester.Id, row.RecipientSysUserId));
        var target = await db.SysUsers.IgnoreQueryFilters().SingleAsync(row => row.PublicId == current.Id);
        Assert.All(facts, fact =>
        {
            Assert.DoesNotContain(password, fact.Summary); Assert.DoesNotContain(target.PasswordHash, fact.Summary);
            Assert.DoesNotContain("privado@example.invalid", fact.Summary); Assert.DoesNotContain("Perfil privado", fact.Summary);
            Assert.DoesNotContain("Motivo privado", fact.Summary); Assert.DoesNotContain("Rol privado", fact.Summary);
        });
        var retained = await db.UserNotifications.AsNoTracking().SingleAsync(row => row.Id == first.Id);
        Assert.True(retained.IsRead); Assert.True(retained.IsArchived); Assert.Equal(first.ReadAt, retained.ReadAt);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceType == "Model" && row.Kind == "ProcessResult");
    }

    private static PutSysUserRequest UserNoticePut194(SysUserResponse current, bool active, string? name = null, Guid[]? roles = null)
        => new() { Username = current.Username, Email = current.Email, DisplayName = name ?? current.DisplayName,
            PersonId = current.PersonId, IsActive = active, SysGroupIds = current.SysGroupIds, SysRoleIds = roles ?? current.SysRoleIds,
            RowVersion = current.RowVersion, SysGroupCollectionVersion = current.SysGroupCollectionVersion,
            SysRoleCollectionVersion = current.SysRoleCollectionVersion, OperationReason = "Motivo privado" };

    private static async Task FinishUserNotice194Async(SataxisDbContext db, SysUser requester, SysUser approver, AccessChangeTaskDto? receipt)
    {
        Assert.NotNull(receipt);
        if (receipt.Executor == "Api")
        {
            Assert.Equal("Applied", receipt.ApplicationStatus);
            Assert.Single(await db.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(receipt.Id)).ToArrayAsync());
            return;
        }
        var task = await TaskAsync(db, receipt);
        await FinishUserTask194Async(db, requester, approver, task);
    }

    private static async Task FinishUserTask194Async(SataxisDbContext db, SysUser requester, SysUser approver, ExecutionQueueItem task)
    {
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task); await ApplyAsync(db, requester, task);
        task = await db.ExecutionQueueItems.SingleAsync(row => row.Id == task.Id);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
    }
}
