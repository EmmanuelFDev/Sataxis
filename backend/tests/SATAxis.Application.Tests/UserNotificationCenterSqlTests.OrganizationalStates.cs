using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task OrganizationalMovementEventsKeepTheirOwnStateAndPersonalHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var center = Center(db, user);
        Guid movementNoticeId = default;
        DateTimeOffset? readAt = null;
        var notices = new List<NotificationOccurrence>();
        foreach (var action in new[] { "Move", "Return" })
        {
            var task = new ExecutionQueueItem { Status = "Completed", PayloadJson = "{}" };
            OrganizationalNoticeMetadata.Write(task, new(1, action, 1, "Persona de prueba", 1,
                null, null, DateTimeOffset.UtcNow, action == "Return", user.Id, null, null));
            db.Add(task);
            await db.SaveChangesAsync();
            foreach (var result in new[] { false, true })
            {
                // Los títulos anteriores ya guardados se presentan con el contrato actual.
                var notice = Occurrence($"org:{task.PublicId:D}:" + (result ? "result:Completed:prueba" : "effective"));
                notice.Kind = OrganizationalNoticeContext.Kind;
                notice.SourceType = OrganizationalNoticeContext.SourceType;
                notice.SourceId = task.PublicId;
                notice.Severity = result ? "Success" : "Information";
                notice.Title = result ? $"Accesos {(action == "Move" ? "del traslado" : "del retorno")}: finalizados"
                    : action == "Move" ? "Traslado efectivo" : "Retorno efectivo";
                notices.Add(notice);
                await new NotificationPublisher(db).PublishAsync(notice, [user.Id], "Solicitante", default);
                await db.SaveChangesAsync();
                if (action == "Move" && !result)
                {
                    movementNoticeId = await db.UserNotifications.Where(row => row.NotificationOccurrenceId == notice.Id)
                        .Select(row => row.PublicId).SingleAsync();
                    await center.SetStateAsync(movementNoticeId, true, false, default);
                    readAt = (await center.DetailAsync(movementNoticeId, default))!.Notification.ReadAt;
                }
            }
            await db.SaveChangesAsync();
        }
        var page = await center.ListAsync(new NotificationListRequest { SortBy = "title", SortDir = "asc" }, false, default);
        Assert.Equal(4, page.Total);
        Assert.Equal(new[] { "Accesos del retorno: finalizados", "Accesos del traslado: finalizados",
            OrganizationalNoticeContext.ReturnStartedTitle, OrganizationalNoticeContext.MovementStartedTitle },
            page.Items.Select(item => item.Title));
        Assert.Equal(2, page.Items.Count(item => item.State!.Code == "Started" && item.State.Label == "Iniciado"));
        Assert.Equal(2, page.Items.Count(item => item.State!.Code == "Completed"));
        foreach (var item in page.Items)
        {
            var detail = (await center.DetailAsync(item.Id, default))!.Notification;
            Assert.Equal(item.Title, detail.Title);
            Assert.Equal(item.State!.Code, detail.State!.Code);
        }
        var started = page.Items.Single(item => item.Id == movementNoticeId);
        Assert.True(started.IsRead);
        Assert.Equal(readAt, started.ReadAt);
        Assert.All(page.Items.Where(item => item.Id != movementNoticeId), item => Assert.False(item.IsRead));
        Assert.Equal(3, (await center.SummaryAsync(default)).UnreadCount);
        var search = await center.ListAsync(new NotificationListRequest { Search = "Unidad–Posición iniciado" }, false, default);
        Assert.Equal(2, search.Total);
        Assert.All(search.Items, item => Assert.Equal("Started", item.State!.Code));
        Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), notice => notice.Title == "Traslado efectivo");
        Assert.Equal(4, await db.UserNotifications.CountAsync());
    }

    [Fact]
    public async Task OrganizationalSchedulingCancellationAndTechnicalResultsHaveDistinctStates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var cases = new[]
        {
            ("Move", "scheduled", "Information", "Scheduled", "Programado"),
            ("Return", "scheduled", "Information", "Scheduled", "Programado"),
            ("Assignment", "scheduled", "Information", "Scheduled", "Programado"),
            ("Primary", "scheduled", "Information", "Scheduled", "Programado"),
            ("Close", "scheduled", "Information", "Scheduled", "Programado"),
            ("CancelMovement", "effective", "Information", "Cancelled", "Cancelado"),
            ("CancelReturn", "effective", "Information", "Cancelled", "Cancelado"),
            ("CancelAssignment", "effective", "Information", "Cancelled", "Cancelado"),
            ("CancelClosure", "effective", "Information", "Cancelled", "Cancelado"),
            ("Move", "result:Completed:prueba", "Success", "Completed", "Completado"),
            ("Return", "result:Completed:prueba", "Warning", "Warning", "Con advertencias"),
            ("Move", "result:Failed:prueba", "Error", "Failed", "Con errores"),
            ("Return", "result:Rejected:prueba", "Warning", "Rejected", "Con rechazos"),
            ("Move", "result:Cancelled:prueba", "Warning", "Cancelled", "Con cancelaciones"),
            ("Return", "attention:prueba", "Warning", "RequiresAttention", "Requiere atención")
        };
        var notices = new List<NotificationOccurrence>();
        foreach (var (action, stage, severity, _, _) in cases)
        {
            var task = new ExecutionQueueItem { Status = "Completed", PayloadJson = "{}" };
            OrganizationalNoticeMetadata.Write(task, new(1, action, 1, "Persona de prueba", 1,
                null, null, DateTimeOffset.UtcNow, false, user.Id, null, null));
            db.Add(task);
            await db.SaveChangesAsync();
            var notice = Occurrence($"org:{task.PublicId:D}:{stage}");
            notice.Kind = OrganizationalNoticeContext.Kind;
            notice.SourceType = OrganizationalNoticeContext.SourceType;
            notice.SourceId = task.PublicId;
            notice.Severity = severity;
            notices.Add(notice);
            await new NotificationPublisher(db).PublishAsync(notice, [user.Id], "Solicitante", default);
        }
        await db.SaveChangesAsync();
        var states = await NotificationEventStateQuery.ReadAsync(db, notices, default);
        for (var index = 0; index < cases.Length; index++)
        {
            Assert.Equal(cases[index].Item4, states[notices[index].PublicId].Code);
            Assert.Equal(cases[index].Item5, states[notices[index].PublicId].Label);
        }
    }
}
