using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccountOwnershipGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task AccountOwnershipEvent194KeepsOneCauseAndNeverNotifiesEitherHolder(bool governed, bool unlink)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        foreach (var policy in await setup.ActionGovernancePolicies.ToArrayAsync())
            policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
        setup.AddRange(new SysUser { Username = "titular-anterior", Email = "anterior194@example.invalid", PersonId = data.Previous.Id, IsActive = true },
            new SysUser { Username = "titular-nuevo", Email = "nuevo194@example.invalid", PersonId = data.Next.Id, IsActive = true }); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var service = Service(db, data);
        var changed = unlink ? await service.UnlinkPersonAsync(data.Account.PublicId, operationReason: "Motivo privado")
            : await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId, operationReason: "Motivo privado");
        Assert.Equal(OperationStatus.Success, changed.Status);
        // La titularidad se aplica mediante el Worker también con política inmediata.
        // Esta política cambia el despacho, no anticipa el titular efectivo.
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            Assert.Equal(OperationStatus.Success, (await ApplyAsync(db, service, root)).Status);
            Assert.Equal(OperationStatus.Success, (await ApplyAsync(db, service, root)).Status);
            root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind); Assert.Equal(data.Account.PublicId, fact.ResourceId);
        Assert.DoesNotContain("privado", fact.Summary);
        Assert.Equal(data.Requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        var account = await db.Accounts.AsNoTracking().SingleAsync(); Assert.False(account.IsMainAccount);
        Assert.Equal(unlink ? (long?)null : data.Next.Id, account.PersonId);
        var repeated = unlink ? await service.UnlinkPersonAsync(data.Account.PublicId, operationReason: "Confirmar titularidad")
            : await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId, operationReason: "Confirmar titularidad");
        Assert.Equal(OperationStatus.Success, repeated.Status);
        Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }
}
