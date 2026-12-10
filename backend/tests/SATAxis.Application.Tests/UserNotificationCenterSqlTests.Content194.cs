using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Catalog", "ProcessStarted", "started", "Started", "Iniciado")]
    [InlineData("Catalog", "ProcessControl", "control:resume:1", "Resumed", "Pausa retirada")]
    [InlineData("Catalog", "ProcessResult", "result:Cancelled:1", "Cancelled", "Con cancelaciones")]
    [InlineData("Catalog", "ProcessResult", "result:Rejected:1", "Rejected", "Con rechazos")]
    [InlineData("Execution", "ProcessResult", "result:1:Cancelled:1", "Cancelled", "Con cancelaciones")]
    [InlineData("Execution", "ProcessResult", "result:1:Rejected:1", "Rejected", "Con rechazos")]
    public async Task CatalogState194LabelsTheConsequenceWithoutRewritingTheFact(string sourceType, string kind, string phase, string code, string label)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var id = Guid.NewGuid();
        var fact = new NotificationOccurrence { SourceType = sourceType, SourceId = id, ResourceId = Guid.NewGuid(),
            ResourceType = sourceType == "Catalog" ? nameof(LaborRole) : nameof(SecurityMatrix),
            EventKey = $"{(sourceType == "Catalog" ? "catalog" : "independent-process")}:{id:D}:{phase}", Kind = kind,
            Title = "Hecho histórico", Summary = "Resumen original", PermissionModule = "access-change-tasks", OccurredAt = DateTimeOffset.UtcNow };
        await new NotificationPublisher(db).PublishAsync(fact, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var copy = await db.UserNotifications.SingleAsync(); copy.IsArchived = true; copy.IsRead = true; await db.SaveChangesAsync();
        var version = copy.RowVersion.ToArray();
        var detail = (await Center(db, user).DetailAsync(copy.PublicId, default))!;
        Assert.Equal(code, detail.Notification.State!.Code); Assert.Equal(label, detail.Notification.State.Label);
        Assert.Equal("Hecho histórico", detail.Notification.Title); Assert.True(detail.Notification.IsRead); Assert.True(detail.Notification.IsArchived);
        Assert.Equal(version, detail.Notification.RowVersion is { } encoded ? Convert.FromBase64String(encoded) : []);
        Assert.Single(await db.UserNotifications.ToArrayAsync()); Assert.Single(await db.NotificationOccurrences.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task Annotation194LinksOnlyItsExactAuthorizedItemAndKeepsPrivateTextOutOfTheNotice()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var users = await UsersAsync(setup);
        var owner = new Person { EmployeeNumber = "OWNER194", FirstName = "Luis", LastName = "Prueba" };
        setup.Add(owner); await setup.SaveChangesAsync();
        users[1].PersonId = owner.Id;
        setup.RemoveRange(await setup.SysUserRoles.Where(x => x.SysUserId == users[1].Id).ToArrayAsync());
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(users[0]));
        var campaign = new CertificationCampaign { Code = "ITEM194", Name = "Campaña de prueba" };
        db.Add(campaign); await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-ITEM194", OwnerPersonIdSnapshot = owner.Id };
        db.Add(run); await db.SaveChangesAsync();
        var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = 7 };
        db.Add(item); await db.SaveChangesAsync();
        var annotation = new CertificationItemAnnotation { CertificationItemId = item.Id, AnnotationNumber = 1, Comment = "Comentario privado194", FileName = "privado194.pdf" };
        db.Add(annotation); await db.SaveChangesAsync();
        await RegisteredRunNotice.AnnotationAsync(db, item, annotation, default);
        var copy = await db.UserNotifications.SingleAsync(x => x.Occurrence.SourceType == RegisteredRunNotice.Source && x.RecipientSysUserId == users[0].Id);
        var detail = (await Center(db, users[0]).DetailAsync(copy.PublicId, default))!;
        Assert.Equal("Fecha de registro", detail.Notification.EventDateLabel);
        Assert.Contains(detail.Resources!, link => link.Kind == "certificationItem" && link.Id == item.PublicId && link.ParentId == run.PublicId);
        Assert.DoesNotContain("privado194", detail.Notification.Summary); Assert.DoesNotContain("Comentario", detail.Notification.Summary);
        Assert.Null(detail.Context); Assert.Single(await db.NotificationOccurrences.ToArrayAsync());
        var basicCopy = await db.UserNotifications.SingleAsync(x => x.Occurrence.SourceType == RegisteredRunNotice.Source && x.RecipientSysUserId == users[1].Id);
        var basic = (await new UserNotificationCenterService(db, new Actor(users[1], [])).DetailAsync(basicCopy.PublicId, default))!;
        Assert.Null(basic.Context); Assert.Empty(basic.Resources!); Assert.False(basic.CanOpenOrigin);
        Assert.DoesNotContain("privado194", basic.Notification.Summary);
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
