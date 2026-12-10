using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Infrastructure.Data;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectedModelClearsTheEntityAndFindsItsPersonalNoticeOutsideTheRecentWindow()
    {
        Actor? httpActor = null;
        await using var fixture = new PartialUpdateSqlFixture { ApplyPublicIdentifierResponseFilter = true,
            ConfigureServices = services => services.AddScoped<IUserNotificationCenterService>(provider =>
                new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), httpActor!)) };
        await fixture.InitializeAsync();
        long taskId; Guid publicTask; Guid noticeId; Guid appId; SysUser[] users;
        DateTimeOffset receivedAfter;
        await using (var db = fixture.CreateContext())
        {
            users = await UsersAsync(db);
            httpActor = new Actor(users[0]);
            var app = new BusinessApplication { Code = "REJECT", Name = "Nombre original" };
            db.Add(app); await db.SaveChangesAsync(); appId = app.PublicId;
            var task = VisibilityModel(app.Id, users[0].Id, "Paused");
            db.Add(task); await db.SaveChangesAsync(); taskId = task.Id; publicTask = task.PublicId;
            var workflow = new ApprovalWorkflow { SourceType = "Model", SourceId = publicTask,
                RequesterSysUserId = users[0].Id, Title = "Modificar Nombre original",
                ResourceType = nameof(BusinessApplication), ResourceId = app.PublicId,
                Levels = [new() { UserId = users[1].PublicId, Label = "Aprobador" }] };
            db.Add(workflow); await db.SaveChangesAsync();
            receivedAfter = DateTimeOffset.UtcNow;
            await new ApprovalWorkflowService(db).DecideAsync("Model", publicTask, new Actor(users[1]), false, "Cambio rechazado", default);
            task.Status = "Rejected"; task.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            noticeId = await db.UserNotifications.Where(row => row.RecipientSysUserId == users[0].Id
                && row.Occurrence.Kind == "ApprovalResolved").Select(row => row.PublicId).SingleAsync();
            for (var index = 0; index < 30; index++)
                await new NotificationPublisher(db).PublishAsync(Occurrence($"posterior-{index}"), [users[0].Id], "Prueba", default);
            await db.SaveChangesAsync();
        }
        await using var check = fixture.CreateContext();
        var center = Center(check, users[0]);
        Assert.DoesNotContain((await center.SummaryAsync(default)).Recent, row => row.Id == noticeId);
        var result = Assert.Single(await center.OperationResultsAsync(new() { TaskIds = [publicTask], ReceivedAfter = receivedAfter }, default));
        Assert.Equal(noticeId, result.Notification.Id); Assert.Equal(publicTask, result.TaskId);
        Assert.Equal("Rejected", result.Outcome); Assert.False(result.ModelApplied);
        Assert.False(result.Notification.IsRead); Assert.False(result.Notification.IsArchived);
        Assert.NotNull(await center.DetailAsync(noticeId, default));
        Assert.Empty(await Center(check, users[1]).OperationResultsAsync(new() { TaskIds = [publicTask] }, default));
        var appRow = await check.BusinessApplications.SingleAsync(app => app.PublicId == appId);
        Assert.Equal("Nombre original", appRow.Name);
        Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(check, nameof(BusinessApplication), new Dictionary<long, Guid> { [appRow.Id] = appId }));
        Assert.Equal("Rejected", (await check.ExecutionQueueItems.SingleAsync(task => task.Id == taskId)).Status);
        await fixture.StartAsync(provider => new MyNotificationsController(provider.GetRequiredService<IUserNotificationCenterService>()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = new OperationNotificationRequest { TaskIds = [publicTask], ReceivedAfter = receivedAfter };
        var http = await fixture.Client.PostAsJsonAsync("/api/mynotifications/operationresults", request);
        Assert.Equal(System.Net.HttpStatusCode.OK, http.StatusCode);
        Assert.Equal(noticeId, Assert.Single((await http.Content.ReadFromJsonAsync<OperationNotificationDto[]>())!).Notification.Id);
        Assert.DoesNotContain("internalId", await http.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest,
            (await fixture.Client.PostAsJsonAsync("/api/mynotifications/operationresults", new OperationNotificationRequest())).StatusCode);
        httpActor = new Actor(users[1]);
        var other = await fixture.Client.PostAsJsonAsync("/api/mynotifications/operationresults", request);
        Assert.Empty((await other.Content.ReadFromJsonAsync<OperationNotificationDto[]>())!);
        await using (var db = fixture.CreateContext())
        {
            (await db.SysUsers.SingleAsync(user => user.Id == users[1].Id)).IsActive = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(System.Net.HttpStatusCode.Forbidden,
            (await fixture.Client.PostAsJsonAsync("/api/mynotifications/operationresults", request)).StatusCode);
        fixture.SetRole(null);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized,
            (await fixture.Client.PostAsJsonAsync("/api/mynotifications/operationresults", request)).StatusCode);
        await center.SetStateAsync(noticeId, true, false, default);
        Assert.True(Assert.Single(await center.OperationResultsAsync(new() { TaskIds = [publicTask] }, default)).Notification.IsRead);
        Assert.Equal("Rejected", (await check.ExecutionQueueItems.AsNoTracking().SingleAsync(task => task.Id == taskId)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OlderCompletedRootTracksGrandchildrenAndDomainVerificationUntilItsRealEnd()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long appId; Guid appPublicId; Guid finishedBranch; long rootId; long accessId; long leafId; SysUser user;
        Guid terminalNotice;
        await using (var db = fixture.CreateContext())
        {
            user = (await UsersAsync(db))[0];
            var app = new BusinessApplication { Code = "DEEP", Name = "Aplicación con accesos derivados" };
            db.Add(app); await db.SaveChangesAsync(); appId = app.Id; appPublicId = app.PublicId;
            var root = VisibilityModel(app.Id, user.Id, "Running"); db.Add(root); await db.SaveChangesAsync(); rootId = root.Id;
            var middle = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                EntityType = nameof(Person), ParentExecutionQueueItemId = root.Id, Status = "Running" };
            var access = new AccessRemediationTask { TaskNumber = "VIS-DEEP", Status = "Running", CreatedBySysUserId = user.Id };
            db.AddRange(middle, access); await db.SaveChangesAsync(); accessId = access.Id;
            var leaf = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = middle.Id, Status = "Running" };
            db.Add(leaf); await db.SaveChangesAsync(); leafId = leaf.Id;
            root.Status = middle.Status = "Completed"; root.FinishedAt = middle.FinishedAt = DateTimeOffset.UtcNow;
            var sibling = VisibilityModel(app.Id, user.Id, "Completed");
            sibling.ParentExecutionQueueItemId = root.Id;
            db.Add(sibling); finishedBranch = sibling.PublicId;
            db.Add(VisibilityModel(app.Id, user.Id, "Cancelled"));
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId });
            var active = Assert.Single(summaries[appId]); Assert.Equal(1, active.ChildSummary.Active);
            Assert.Equal(3, active.ChildSummary.Total);
            Assert.Empty(await Center(db, user).OperationResultsAsync(new() { TaskIds = [finishedBranch] }, default));
            var access = await db.AccessRemediationTasks.SingleAsync(task => task.Id == accessId);
            var leaf = await db.ExecutionQueueItems.SingleAsync(task => task.Id == leafId);
            access.Status = "VerificationPending"; access.ExecutedAt = DateTimeOffset.UtcNow;
            leaf.Status = "Completed"; leaf.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId });
            var pending = Assert.Single(summaries[appId]); Assert.Equal(1, pending.ChildSummary.VerificationPending);
            Assert.Equal("PendingVerification", pending.PresentationState);
            Assert.Empty(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            var access = await db.AccessRemediationTasks.SingleAsync(task => task.Id == accessId);
            access.Status = "Failed"; access.VerifiedAt = access.ExecutedAt!.Value.AddSeconds(-1);
            await db.SaveChangesAsync();
            Assert.Equal(1, Assert.Single((await GovernedOperationSummaryQuery.LatestByEntityAsync(db,
                nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId }))[appId]).ChildSummary.VerificationPending);
            // El fallo terminal se comunica una sola vez aunque la verificación siga pendiente (CA24-05).
            var failure = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [finishedBranch] }, default));
            Assert.Equal("Failed", failure.Outcome);
            terminalNotice = failure.Notification.Id;
            access.Status = "Failed"; access.VerifiedAt = DateTimeOffset.UtcNow; access.ResultSummary = "La verificación confirmó el resultado fallido.";
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId }));
            var root = await db.ExecutionQueueItems.SingleAsync(task => task.Id == rootId);
            var result = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [root.PublicId] }, default));
            Assert.True(result.ModelApplied); Assert.Equal("Failed", result.Outcome);
            Assert.Equal(terminalNotice, result.Notification.Id);
            var branchResult = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [finishedBranch] }, default));
            Assert.Equal(result.Notification.Id, branchResult.Notification.Id);
            Assert.Equal("Failed", branchResult.Outcome);
            Assert.Equal("Error", result.Notification.Severity);
            Assert.Equal("El proceso finalizó con errores.", result.Notification.Summary);
            var evidence = Assert.Single(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            Assert.Contains("no revierte", evidence.Summary);
            Assert.Contains("verificación sigue pendiente", evidence.Summary);
            root.ProgressMessage = "Consulta posterior al resultado"; await db.SaveChangesAsync();
            Assert.Single(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            Assert.Equal("Failed", (await db.AccessRemediationTasks.SingleAsync(task => task.Id == accessId)).Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UncertainExternalWriteStaysVisibleUntilItsLedgerIsResolvedWithoutRewritingFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long appId; Guid appPublicId; long accessId; SysUser user;
        Guid failureId;
        await using (var db = fixture.CreateContext())
        {
            user = (await UsersAsync(db))[0];
            var app = new BusinessApplication { Code = "UNCERTAIN", Name = "Aplicación con resultado incierto" };
            db.Add(app); await db.SaveChangesAsync(); appId = app.Id; appPublicId = app.PublicId;
            var root = VisibilityModel(app.Id, user.Id, "Running");
            var access = new AccessRemediationTask { TaskNumber = "VIS-UNCERTAIN", Status = "Failed", CreatedBySysUserId = user.Id };
            db.AddRange(root, access); await db.SaveChangesAsync(); accessId = access.Id;
            db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = root.Id,
                Status = "Failed", FinishedAt = DateTimeOffset.UtcNow });
            db.Add(new SapRoleWriteAttempt { AccessRemediationTaskId = access.Id, AccountName = "PRUEBA", SapClient = "001", TargetFingerprint = new string('a', 64) });
            root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var pending = Assert.Single((await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId }))[appId]);
            Assert.True(pending.ChildSummary.Active > 0); Assert.Equal(1, pending.ChildSummary.VerificationPending);
            Assert.Equal("RequiresAttention", pending.PresentationState);
            // El fallo terminal se informa una vez. La incertidumbre sigue bloqueando la operación.
            var failure = await db.NotificationOccurrences.SingleAsync(row => row.EventKey.StartsWith("governedresult:"));
            Assert.Equal("Error", failure.Severity);
            Assert.Contains("verificación sigue pendiente", failure.Summary);
            failureId = failure.PublicId;
            var access = await db.AccessRemediationTasks.SingleAsync(row => row.Id == accessId);
            access.Status = "Verified";
            access.VerifiedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            var stillUncertain = Assert.Single((await GovernedOperationSummaryQuery.LatestByEntityAsync(db,
                nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId }))[appId]);
            Assert.Equal(1, stillUncertain.ChildSummary.VerificationPending);
            Assert.Equal(failureId, (await db.NotificationOccurrences.SingleAsync(row => row.EventKey.StartsWith("governedresult:"))).PublicId);
            access.Status = "Failed";
            await db.SaveChangesAsync();
            var attempt = await db.Set<SapRoleWriteAttempt>().SingleAsync(row => row.AccessRemediationTaskId == accessId);
            attempt.ResolvedAt = DateTimeOffset.UtcNow; attempt.ResolutionJson = "{\"result\":\"ReadAndResolved\"}";
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication), new Dictionary<long, Guid> { [appId] = appPublicId }));
            Assert.Equal("Failed", (await db.AccessRemediationTasks.SingleAsync(task => task.Id == accessId)).Status);
            var notice = Assert.Single(await db.UserNotifications.Include(row => row.Occurrence)
                .Where(row => row.RecipientSysUserId == user.Id && row.Occurrence.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            Assert.Equal(failureId, notice.Occurrence.PublicId);
            Assert.Equal("Error", notice.Occurrence.Severity); Assert.False(notice.IsRead); Assert.False(notice.IsArchived);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task VerifiedRecoveryCreatesAnotherResultAndKeepsTheFailedAttemptAndPersonalFlags()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long rootId; long leafId; long accessId; Guid failedNotice; SysUser user;
        await using (var db = fixture.CreateContext())
        {
            user = (await UsersAsync(db))[0];
            var app = new BusinessApplication { Code = "RECOVERED", Name = "Aplicación recuperada" };
            db.Add(app); await db.SaveChangesAsync();
            var root = VisibilityModel(app.Id, user.Id, "Running");
            var access = new AccessRemediationTask { TaskNumber = "VIS-RECOVERED", Status = "Running", CreatedBySysUserId = user.Id };
            db.AddRange(root, access); await db.SaveChangesAsync(); rootId = root.Id; accessId = access.Id;
            var leaf = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = root.Id,
                Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
            db.Add(leaf); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; access.Status = "Failed";
            await db.SaveChangesAsync(); leafId = leaf.Id;
            var failure = Assert.Single(await db.UserNotifications.Include(row => row.Occurrence)
                .Where(row => row.Occurrence.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            failedNotice = failure.PublicId;
            await Center(db, user).SetStateAsync(failedNotice, true, false, default);
            await Center(db, user).SetStateAsync(failedNotice, true, true, default);
        }
        await using (var db = fixture.CreateContext())
        {
            var access = await db.AccessRemediationTasks.SingleAsync(task => task.Id == accessId);
            access.Status = "Verified"; access.ExecutedAt = access.VerifiedAt = DateTimeOffset.UtcNow;
            db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
                EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = leafId,
                Status = "Completed", FinishedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var root = await db.ExecutionQueueItems.SingleAsync(task => task.Id == rootId);
            var current = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [root.PublicId] }, default));
            Assert.Equal("Completed", current.Outcome); Assert.Equal("Success", current.Notification.Severity);
            Assert.NotEqual(failedNotice, current.Notification.Id);
            var old = await db.UserNotifications.SingleAsync(row => row.PublicId == failedNotice);
            Assert.True(old.IsRead); Assert.True(old.IsArchived);
            var historical = (await Center(db, user).DetailAsync(failedNotice, default))!.Notification;
            Assert.Equal("CompletedAfterRetry", historical.State!.Code);
            Assert.Equal("Error", historical.Severity);
            Assert.Equal(current.Notification.OccurredAt, historical.State.ChangedAt);
            Assert.NotNull(historical.State.ResolutionEventId);
            Assert.Equal("Failed", (await db.ExecutionQueueItems.SingleAsync(task => task.Id == leafId)).Status);
            Assert.Equal(2, await db.NotificationOccurrences.CountAsync(row => row.EventKey.StartsWith("governedresult:")));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedDerivedProposalsKeepAncestorsVisibleUntilTheirBlockingReservationsAreResolved()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var app = new BusinessApplication { Code = "PROPOSAL", Name = "Aplicación con propuesta sin resolver" };
        db.Add(app); await db.SaveChangesAsync();
        var root = VisibilityModel(app.Id, user.Id, "Running");
        db.Add(root); await db.SaveChangesAsync();
        var child = VisibilityModel(app.Id, user.Id, "Failed"); child.ParentExecutionQueueItemId = root.Id;
        db.Add(child); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var resourceChild = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
        db.Add(resourceChild); await db.SaveChangesAsync();
        var reservation = new ExecutionQueueItemResource { ExecutionQueueItemId = resourceChild.Id,
            ResourceKey = "person:visibility", ResourceSequence = 1, SafeDescription = "Reserva de Identidad de prueba" };
        db.Add(reservation); await db.SaveChangesAsync();
        db.Add(VisibilityModel(app.Id, user.Id, "Completed")); await db.SaveChangesAsync();
        var pending = (await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication),
            new Dictionary<long, Guid> { [app.Id] = app.PublicId }))[app.Id];
        Assert.Equal(2, pending.Count);
        Assert.All(pending, summary => Assert.Equal("RequiresAttention", summary.PresentationState));
        Assert.Equal(2, pending.Single(summary => summary.TaskId == root.PublicId).ChildSummary.Failed);
        var failures = await Center(db, user).OperationResultsAsync(new() { TaskIds = [root.PublicId, child.PublicId] }, default);
        Assert.Equal(2, failures.Count);
        Assert.All(failures, result => Assert.Equal("Failed", result.Outcome));
        var failureId = Assert.Single(failures.Select(x => x.Notification.Id).Distinct());
        Assert.Single(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
        child.Status = "Cancelled"; child.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal("RequiresAttention", Assert.Single((await GovernedOperationSummaryQuery.LatestByEntityAsync(db,
            nameof(BusinessApplication), new Dictionary<long, Guid> { [app.Id] = app.PublicId }))[app.Id]).PresentationState);
        Assert.Equal(failureId, Assert.Single(await Center(db, user).OperationResultsAsync(
            new() { TaskIds = [root.PublicId] }, default)).Notification.Id);
        reservation.IsDeleted = true; await db.SaveChangesAsync();
        Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication),
            new Dictionary<long, Guid> { [app.Id] = app.PublicId }));
        var result = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [root.PublicId] }, default));
        Assert.Equal(failureId, result.Notification.Id);
        Assert.Single(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
        Assert.Equal("Failed", result.Outcome);
        Assert.Equal("Cancelled", child.Status);
        Assert.Equal("Failed", resourceChild.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingProjectionDoesNotBlockHeartbeatProgressAccessStatusOrRecoveryDuringBusinessTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long roleId; Guid rolePublicId; long leafId; long accessId; long reservationId; const string worker = "Worker de visibilidad";
        await using (var db = fixture.CreateContext())
        {
            var user = (await UsersAsync(db))[0];
            var app = new BusinessApplication { Code = "LOCKS", Name = "Aplicación de prueba" };
            var platform = new TechnicalPlatform { Code = "LOCKS-PLATFORM", Name = "Plataforma de prueba" };
            db.AddRange(app, platform); await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "LOCKS-CONNECTION", Name = "Conexión ficticia",
                TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
            db.Add(connection); await db.SaveChangesAsync();
            var connector = new Connector { Code = "LOCKS-CONNECTOR", Name = "Conector ficticio", TechnicalConnectionId = connection.Id };
            db.Add(connector); await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id });
            var role = new TechnicalRole { Code = "LOCKS-ROLE", Name = "Rol de prueba", BusinessApplicationId = app.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, ConnectorId = connector.Id };
            db.Add(role); await db.SaveChangesAsync(); roleId = role.Id; rolePublicId = role.PublicId;
            var root = VisibilityModel(role.Id, user.Id, "Running"); root.EntityType = nameof(TechnicalRole); root.JobType = ExecutionQueueTypes.RoleModelApplication;
            var access = new AccessRemediationTask { TaskNumber = "VIS-LOCKS", Status = "Running", CreatedBySysUserId = user.Id };
            db.AddRange(root, access); await db.SaveChangesAsync(); accessId = access.Id;
            var leaf = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = root.Id,
                Status = "Running", LockedByWorkerName = worker, LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            db.Add(leaf);
            db.Add(new SapRoleWriteAttempt { AccessRemediationTaskId = access.Id, AccountName = "BLOQUEO", SapClient = "001", TargetFingerprint = new string('b', 64) });
            root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); leafId = leaf.Id;
            var failedWork = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                ParentExecutionQueueItemId = root.Id, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
            db.Add(failedWork); await db.SaveChangesAsync();
            var reservation = new ExecutionQueueItemResource { ExecutionQueueItemId = failedWork.Id,
                ResourceKey = "person:visibility-lock", ResourceSequence = 1, SafeDescription = "Reserva lógica de prueba" };
            db.Add(reservation); await db.SaveChangesAsync(); reservationId = reservation.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            var role = await business.TechnicalRoles.SingleAsync(row => row.Id == roleId, ct);
            role.Name = "Cambio de negocio todavía sin confirmar"; await business.SaveChangesAsync(ct);
            var snapshot = Assert.Single((await GovernedOperationSummaryQuery.LatestByEntityAsync(business,
                nameof(TechnicalRole), new Dictionary<long, Guid> { [roleId] = rolePublicId }, ct))[roleId]);
            Assert.True(GovernedOperationPresentation.BlocksTechnicalModel(snapshot));
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(leafId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(leafId, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Avance confirmado con transacción de negocio abierta"), deadline.Token))!.ProgressPercent);
            var access = await runtime.AccessRemediationTasks.SingleAsync(row => row.Id == accessId, deadline.Token);
            access.Status = "VerificationPending"; access.ExecutedAt = DateTimeOffset.UtcNow;
            var attempt = await runtime.Set<SapRoleWriteAttempt>().SingleAsync(row => row.AccessRemediationTaskId == accessId, deadline.Token);
            attempt.ResolvedAt = DateTimeOffset.UtcNow;
            var reservation = await runtime.ExecutionQueueItemResources.SingleAsync(row => row.Id == reservationId, deadline.Token);
            reservation.SafeDescription = "Reserva actualizada sin esperar al cierre de la transacción";
            await runtime.SaveChangesAsync(deadline.Token);
            Assert.Equal(1, Assert.Single((await GovernedOperationSummaryQuery.LatestByEntityAsync(business,
                nameof(TechnicalRole), new Dictionary<long, Guid> { [roleId] = rolePublicId }, ct))[roleId]).ChildSummary.VerificationPending);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, true), InlineData(false, true), InlineData(false, false)]
    public async Task GovernedResultWaitsForRecipientContinuationAfterQueueCompletion(bool existingChild, bool createQuery)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var app = new BusinessApplication { Code = "GENER194", Name = "Aplicación con continuación de cierre" };
        db.Add(app); await db.SaveChangesAsync();
        var root = VisibilityModel(app.Id, user.Id, "Running");
        root.LockedByWorkerName = "cierre-catalogo-194"; root.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
        db.Add(root); await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), ParentExecutionQueueItemId = root.Id, Status = "Running",
            LockedByWorkerName = "cierre-catalogo-194", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5) };
        if (existingChild)
        { db.Add(child); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync();
        var closing = existingChild ? child : root;
        var continuation = System.Reflection.DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService,
            TemporaryPrimaryMovementSqlTests.LateRecipientContinuation>();
        ExecutionQueueItem? query = null;
        ((TemporaryPrimaryMovementSqlTests.LateRecipientContinuation)continuation).Reevaluate = async () =>
        {
            Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == root.PublicId && row.Kind == "ProcessResult"));
            if (!createQuery) return;
            query = new() { JobType = ExecutionQueueTypes.AccessRemediationObservation,
                ParentExecutionQueueItemId = closing.Id, Status = "Queued" };
            db.Add(query); await db.SaveChangesAsync();
        };
        await new ExecutionQueueService(db, recipientAccess: () => continuation)
            .CompleteOwnedByInternalIdAsync(closing.Id, "cierre-catalogo-194", new(true, "{}", ""));
        if (createQuery)
        {
            Assert.NotNull(query);
            Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == root.PublicId && row.Kind == "ProcessResult"));
            query.Status = "Completed"; query.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        var final = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceId == root.PublicId && row.Kind == "ProcessResult").ToArrayAsync());
        Assert.True(final.OccurredAt >= (query?.FinishedAt ?? root.FinishedAt));
        root.FinishedAt = root.FinishedAt!.Value.AddMinutes(1); await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceId == root.PublicId && row.Kind == "ProcessResult").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompletedOperationKeepsItsResultWhenDerivedEvidenceChangesAndAnExplicitRetryHasItsOwnResult()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long rootId; long childId; Guid noticeId; SysUser user;
        await using (var db = fixture.CreateContext())
        {
            user = (await UsersAsync(db))[0];
            var app = new BusinessApplication { Code = "FINAL-194", Name = "Aplicación con cierre acreditado" };
            db.Add(app); await db.SaveChangesAsync();
            var root = VisibilityModel(app.Id, user.Id, "Running");
            root.Attempts = 1; root.StartedAt = DateTimeOffset.UtcNow;
            db.Add(root); await db.SaveChangesAsync(); rootId = root.Id;
            var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                EntityType = nameof(Person), ParentExecutionQueueItemId = root.Id,
                Status = "Completed", FinishedAt = DateTimeOffset.UtcNow };
            db.Add(child); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(); childId = child.Id;
            var notice = Assert.Single(await db.UserNotifications.Include(row => row.Occurrence)
                .Where(row => row.Occurrence.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            noticeId = notice.PublicId;
            await Center(db, user).SetStateAsync(noticeId, true, false, default);
            await Center(db, user).SetStateAsync(noticeId, true, true, default);
        }
        foreach (var status in new[] { "Running", "Completed", "Cancelled" })
        {
            await using var db = fixture.CreateContext();
            var child = await db.ExecutionQueueItems.SingleAsync(row => row.Id == childId);
            // Enriquecer la fecha y cancelar trabajo ya sustituido cambia la versión técnica,
            // pero no constituye otro intento de la operación que terminó correctamente.
            child.Status = status; child.FinishedAt = status == "Running" ? null : DateTimeOffset.UtcNow;
            var root = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
            root.Attempts++;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Single(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            var result = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [root.PublicId] }, default));
            Assert.Equal(noticeId, result.Notification.Id);
            Assert.Equal("Completed", result.Outcome);
            var historical = await db.UserNotifications.SingleAsync(row => row.PublicId == noticeId);
            Assert.True(historical.IsRead); Assert.True(historical.IsArchived);
        }
        await using (var db = fixture.CreateContext())
        {
            var original = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
            var root = VisibilityModel(original.EntityId!.Value, user.Id, "Running");
            db.Add(root); await db.SaveChangesAsync();
            db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                EntityType = nameof(Person), ParentExecutionQueueItemId = root.Id,
                Status = "Completed", FinishedAt = DateTimeOffset.UtcNow });
            root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var notices = await db.UserNotifications.Include(row => row.Occurrence)
                .Where(row => row.Occurrence.EventKey.StartsWith("governedresult:")).ToArrayAsync();
            Assert.Equal(2, notices.Length);
            Assert.True(notices.Single(row => row.PublicId == noticeId).IsRead);
            Assert.False(notices.Single(row => row.PublicId != noticeId).IsRead);
            var result = Assert.Single(await Center(db, user).OperationResultsAsync(new() { TaskIds = [root.PublicId] }, default));
            Assert.NotEqual(noticeId, result.Notification.Id);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentLateEvidenceAndRetentionKeepTheCompletedAttemptClosed()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long[] childIds; long occurrenceId;
        await using (var db = fixture.CreateContext())
        {
            var user = (await UsersAsync(db))[0];
            var app = new BusinessApplication { Code = "RETEN194", Name = "Aplicación con evidencia posterior" };
            db.Add(app); await db.SaveChangesAsync();
            var root = VisibilityModel(app.Id, user.Id, "Running"); root.Attempts = 1;
            db.Add(root); await db.SaveChangesAsync();
            var children = Enumerable.Range(0, 2).Select(_ => new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person),
                ParentExecutionQueueItemId = root.Id, Status = "Completed", FinishedAt = DateTimeOffset.UtcNow
            }).ToArray();
            db.AddRange(children); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(); childIds = children.Select(child => child.Id).ToArray();
            var notice = Assert.Single(await db.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
            occurrenceId = notice.Id; notice.OccurredAt = DateTimeOffset.UtcNow.AddDays(-181);
            var copy = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == notice.Id);
            copy.IsRead = true; copy.ReadAt = notice.OccurredAt;
            await db.SaveChangesAsync();
            await new NotificationRetentionService(db).PurgeAsync(default); db.ChangeTracker.Clear();
            Assert.False(await db.UserNotifications.AnyAsync(row => row.NotificationOccurrenceId == occurrenceId));
            Assert.True(await db.NotificationOccurrences.AnyAsync(row => row.Id == occurrenceId));
        }
        await Task.WhenAll(childIds.Select(async id =>
        {
            await using var db = fixture.CreateContext();
            var child = await db.ExecutionQueueItems.SingleAsync(row => row.Id == id);
            child.FinishedAt = child.FinishedAt!.Value.AddMinutes(1);
            await db.SaveChangesAsync();
        }));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.NotificationOccurrences.Where(row => row.EventKey.StartsWith("governedresult:")).ToArrayAsync());
        Assert.False(await verify.UserNotifications.AnyAsync(row => row.NotificationOccurrenceId == occurrenceId));
    }

    private static ExecutionQueueItem VisibilityModel(long entityId, long userId, string status) => new()
    {
        EntityType = nameof(BusinessApplication), EntityId = entityId,
        JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
        RequestedBySysUserId = userId, Status = status,
        FinishedAt = status is "Completed" or "Failed" or "Rejected" or "Cancelled" ? DateTimeOffset.UtcNow : null,
        PayloadJson = "{}"
    };
}
