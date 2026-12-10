using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EveryRecipientSeesTheOriginalLevelDecisionAndKeepsPersonalReceipt(bool approveFinalLevel)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var group = new SysGroup { Code = "LEVEL-STATE", Name = "Seguridad", IsActive = true };
        db.Add(group); await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(users.Select(user => new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id }));
        await db.SaveChangesAsync();
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[1],
            [new() { GroupId = group.PublicId }, new() { GroupId = group.PublicId }], allowSelfApproval: true);
        db.Add(queue); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        var original = await db.UserNotifications.Include(x => x.Occurrence)
            .Where(x => x.Occurrence.ApprovalLevel == 1).OrderBy(x => x.RecipientSysUserId).ToArrayAsync();
        Assert.Equal(2, original.Length);
        await Center(db, users[1]).SetStateAsync(original[1].PublicId, true, false, default);
        await Center(db, users[1]).SetStateAsync(original[1].PublicId, true, true, default);
        var received = original.Select(x => (x.PublicId, x.CreatedAt, x.ReadAt, x.Occurrence.OccurredAt, x.IsArchived, x.IsRead)).ToArray();
        Assert.Equal("Pending", (await Center(db, users[0]).DetailAsync(original[0].PublicId, default))!.Notification.State!.Code);
        await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId, new Actor(users[0]), true,
            "Primer nivel aprobado", default, workflow.PublicId, 1);
        await db.SaveChangesAsync();
        var firstDecision = await db.ApprovalWorkflowDecisions.SingleAsync();
        for (var index = 0; index < users.Length; index++)
        {
            // Otra conexión representa la sesión del destinatario que no emitió el voto.
            await using var reader = fixture.CreateContext();
            var center = Center(reader, users[index]);
            var detail = (await center.DetailAsync(original[index].PublicId, default))!;
            Assert.Equal("Approved", detail.Notification.State!.Code);
            Assert.Equal(firstDecision.DecidedAt, detail.Notification.State.DecidedAt);
            Assert.Equal(users[0].Username, detail.Notification.State.DecidedBy);
            Assert.Equal("Pending", detail.ApprovalFlow!.Status);
            Assert.Equal(2, detail.ApprovalFlow.CurrentLevel);
            Assert.False(detail.Notification.CanApprove); Assert.False(detail.Notification.RequiresAction);
            Assert.Equal(firstDecision.DecidedAt, detail.ApprovalSteps[0].DecidedAt);
            Assert.Equal(users[0].Username, detail.ApprovalSteps[0].DecidedBy);
            Assert.Equal(users[0].DisplayName, detail.ApprovalSteps[0].DecidedByAccountDisplayName);
            Assert.True(string.IsNullOrEmpty(detail.ApprovalSteps[0].DecidedByPersonName));
            Assert.Equal(detail.ApprovalSteps, detail.ApprovalFlow.Steps);
            var list = await center.ListAsync(new NotificationListRequest { Archived = index == 1 }, false, default);
            var notice = Assert.Single(list.Items.Where(x => x.Id == original[index].PublicId));
            Assert.Equal("Approved", notice.State!.Code); Assert.StartsWith("Aprobación requerida (nivel 1): ", notice.Title);
            Assert.Equal("Nivel aprobado", notice.State.Label);
            Assert.Equal("Attention", notice.Severity); Assert.Equal(received[index].CreatedAt, notice.ReceivedAt);
            Assert.Equal(received[index].OccurredAt, notice.OccurredAt); Assert.Equal(received[index].ReadAt, notice.ReadAt);
            Assert.Equal(received[index].IsArchived, notice.IsArchived); Assert.Equal(received[index].IsRead, notice.IsRead);
            Assert.Equal("Approved", (await center.SummaryAsync(default)).Recent.Single(x => x.Id == notice.Id).State!.Code);
        }
        await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId, new Actor(users[1]), approveFinalLevel,
            "Decisión del segundo nivel", default, workflow.PublicId, 2);
        await db.SaveChangesAsync();
        await using var finalReader = fixture.CreateContext();
        var finalCenter = Center(finalReader, users[1]);
        var previous = (await finalCenter.DetailAsync(original[1].PublicId, default))!;
        Assert.Equal("Approved", previous.Notification.State!.Code);
        Assert.Equal(approveFinalLevel ? "Approved" : "Rejected", previous.ApprovalFlow!.Status);
        var second = await finalReader.UserNotifications.Include(x => x.Occurrence)
            .SingleAsync(x => x.RecipientSysUserId == users[1].Id && x.Occurrence.Kind == "ApprovalPending" && x.Occurrence.ApprovalLevel == 2);
        var resolved = (await finalCenter.DetailAsync(second.PublicId, default))!;
        Assert.Equal(approveFinalLevel ? "Approved" : "Rejected", resolved.Notification.State!.Code);
        Assert.NotNull(resolved.Notification.State.DecidedAt);
        Assert.False(resolved.Notification.CanApprove); Assert.False(resolved.Notification.CanReject);
        await db.SysUsers.Where(x => x.Id == users[0].Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.IsDeleted, true));
        var history = (await finalCenter.DetailAsync(original[1].PublicId, default))!;
        Assert.Equal(users[0].Username, history.ApprovalSteps[0].DecidedBy);
        Assert.Equal(users[0].DisplayName, history.ApprovalSteps[0].DecidedByAccountDisplayName);
    }

    [Fact]
    public async Task PendingNoticeSeparatesPersonalEligibilityCancellationAndDeletedResources()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var group = new SysGroup { Code = "CURRENT", Name = "Aprobadores", IsActive = true };
        var position = new Position { Code = "CURRENT", Name = "Posición" };
        db.AddRange(group, position); await db.SaveChangesAsync();
        var membership = new SysUserGroup { SysUserId = users[0].Id, SysGroupId = group.Id };
        db.Add(membership); await db.SaveChangesAsync();
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[1], [new() { GroupId = group.PublicId }]);
        queue.EntityId = position.Id;
        db.Add(queue); await db.SaveChangesAsync();
        var notice = await db.UserNotifications.SingleAsync();
        db.Remove(membership); await db.SaveChangesAsync();
        var center = Center(db, users[0]);
        var pending = (await center.DetailAsync(notice.PublicId, default))!;
        Assert.Equal("Pending", pending.Notification.State!.Code);
        Assert.False(pending.Notification.CanApprove); Assert.False(pending.Notification.RequiresAction);
        Assert.Equal(0, (await center.ListAsync(new NotificationListRequest { RequiresAction = true }, false, default)).Total);

        // Simula una fuente terminal con el flujo todavía pendiente: no puede presentarse como accionable.
        foreach (var terminal in new[] { "Cancelled", "Running", "Completed", "Failed" })
        {
            await db.ExecutionQueueItems.Where(x => x.Id == queue.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, terminal));
            var state = (await center.DetailAsync(notice.PublicId, default))!.Notification;
            Assert.Equal(terminal == "Cancelled" ? "Cancelled" : "Unavailable", state.State!.Code);
            Assert.False(state.CanApprove);
        }
        await db.ExecutionQueueItems.Where(x => x.Id == queue.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "Paused"));
        position.IsDeleted = true; await db.SaveChangesAsync();
        var deleted = (await center.DetailAsync(notice.PublicId, default))!.Notification;
        Assert.True(deleted.ResourceDeleted); Assert.Equal("Unavailable", deleted.State!.Code);
    }

    [Fact]
    public async Task EventStatesKeepExecutionVerificationAndLaterAttemptsSeparate()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var cases = new[]
        {
            ("ProcessResult", "Error", "Informe: con error", "Failed"),
            ("ProcessResult", "Success", "Informe: completado", "Completed"),
            ("ProcessResult", "Warning", "Informe: cancelado", "Cancelled"),
            ("ConnectorFailure", "Error", "Falló el conector", "Failed"),
            ("ConnectorRecovery", "Success", "Se recuperó el conector", "Recovered"),
            ("AccessExecutionResult", "Information", "Acceso ejecutado", "Executed"),
            ("AccessVerificationResult", "Success", "Acceso verificado", "Verified"),
            ("ApprovalResolved", "Warning", "Solicitud rechazada", "Rejected")
        };
        foreach (var (kind, severity, title, _) in cases)
        {
            var occurrence = Occurrence(title); occurrence.Kind = kind; occurrence.Severity = severity; occurrence.Title = title;
            await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default);
        }
        await db.SaveChangesAsync();
        var page = await Center(db, user).ListAsync(new NotificationListRequest(), false, default);
        foreach (var (_, _, title, code) in cases)
            Assert.Equal(code, Assert.Single(page.Items.Where(x => x.Title == title)).State!.Code);
    }
}
