using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task RelatedNoticesAndIdentifierSearchOnlyReturnTheRecipientsAuthorizedCopies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var first = Occurrence("ux-start"); first.Kind="ProcessStarted";
        var final = Occurrence("ux-final"); final.SourceId=first.SourceId;
        var privateNotice = Occurrence("ux-private"); privateNotice.SourceId=first.SourceId;
        var publisher = new NotificationPublisher(db);
        await publisher.PublishAsync(first,[users[0].Id],"Solicitante",default);
        await publisher.PublishAsync(final,[users[0].Id],"Solicitante",default);
        await publisher.PublishAsync(privateNotice,[users[1].Id],"Solicitante",default);
        await db.SaveChangesAsync();
        var copies=await db.UserNotifications.AsNoTracking().ToArrayAsync();
        var firstCopy=copies.Single(copy=>copy.NotificationOccurrenceId==first.Id);
        var finalCopy=copies.Single(copy=>copy.NotificationOccurrenceId==final.Id);
        var service=Center(db,users[0]); var detail=await service.DetailAsync(firstCopy.PublicId,default);
        Assert.Equal(finalCopy.PublicId,Assert.Single(detail!.RelatedNotifications).Id);
        var found=await service.ListAsync(new NotificationListRequest {Search=finalCopy.PublicId.ToString()},false,default);
        Assert.Equal(finalCopy.PublicId,Assert.Single(found.Items).Id);
        var forbidden=await service.ListAsync(new NotificationListRequest {Search=privateNotice.PublicId.ToString()},false,default);
        Assert.Empty(forbidden.Items);
        Assert.Equal(3,await db.NotificationOccurrences.CountAsync()); Assert.Equal(3,await db.UserNotifications.CountAsync());
        Assert.All(await db.UserNotifications.AsNoTracking().ToArrayAsync(),copy=>Assert.False(copy.IsRead));
    }
}
