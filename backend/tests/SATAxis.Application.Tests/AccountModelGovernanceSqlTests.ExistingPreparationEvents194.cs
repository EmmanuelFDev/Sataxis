using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ExistingAccountPreparationWaitsForIdentityAndHasNoExtraStartUnlessTheCommandIsMixed(
        bool hasExpectedAccess, bool changeNotes)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, false);
        data.Account.Status = "Active";
        if (!hasExpectedAccess)
            seed.Remove(await seed.PersonAdditionalLaborRoleAssignments.SingleAsync(row => row.PersonId == data.Person.Id));
        await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var account = await db.Accounts.SingleAsync(row => row.Id == data.Account.Id);
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, account.PublicId, new()
        {
            RowVersion = account.RowVersion, Username = account.Username, Status = account.Status,
            Notes = changeNotes ? "Cambio adicional de datos" : account.Notes,
            Preparation = new(data.NewConnector.PublicId, [data.NewRelation.BusinessApplication.PublicId]),
            OperationReason = "Vincular la Cuenta sin aplicar permisos"
        });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync();
        await ApplyAccountNotice194Async(db, data.Requester, root);
        await FinishAccountNotice194Async(db, root);
        var identity = Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal("GovernedAccountResolveOrLink", identity.RemediationType);
        Assert.Null(identity.TechnicalRoleId); Assert.Null(identity.TechnicalPermissionId);
        Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        Assert.Equal(changeNotes ? 1 : 0, await db.NotificationOccurrences.CountAsync(row => row.Kind == "ProcessStarted"));
        foreach (var child in await db.ExecutionQueueItems.Where(row => row.EntityType == nameof(AccessRemediationTask)).ToArrayAsync())
            await FinishAccountNotice194Async(db, child);
        identity.Status = AccessRemediationStatuses.Verified; identity.VerifiedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var final = Assert.Single(await AccountFacts194(db).ToArrayAsync());
        Assert.Equal("Success", final.Severity);
        Assert.Equal(changeNotes ? 2 : 1, await db.NotificationOccurrences.CountAsync(row => row.SourceType == "Catalog"));
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            copy => Assert.Equal(data.Requester.Id, copy.RecipientSysUserId));
        Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
