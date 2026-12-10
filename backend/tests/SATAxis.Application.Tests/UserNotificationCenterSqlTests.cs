using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task HttpSettingsAcceptsExplicitNullOwnerButRejectsItsOmission()
    {
        Actor? actor = null;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ApplyPublicIdentifierResponseFilter = true,
            ConfigureServices = services =>
            {
                services.AddScoped<IUserNotificationCenterService>(provider =>
                    new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), actor!));
                services.AddScoped<IResourcePermissionEvaluator>(provider =>
                    new ResourcePermissionEvaluator(provider.GetRequiredService<SataxisDbContext>(), actor!));
            }
        };
        await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            actor = new Actor((await UsersAsync(db))[0], ["ADMIN_NOTIFICACIONES_PRUEBA"]);
            var role = await db.SysRoles.SingleAsync();
            role.Code = actor.Roles.Single();
            db.SysRoleResourcePermissions.Add(new() { SysRoleId = role.Id, PermissionKey = NotificationAdministrationPermissions.ManageSettings });
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new MyNotificationsController(provider.GetRequiredService<IUserNotificationCenterService>()));
        fixture.SetRole(actor!.Roles.Single());
        using var response = await fixture.Client.GetAsync("/api/mynotifications/settings");
        response.EnsureSuccessStatusCode();
        using var initial = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(initial.RootElement.TryGetProperty("generalTechnicalOwnerPersonId", out _));
        var version = initial.RootElement.GetProperty("rowVersion").GetString();
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, "/api/mynotifications/settings",
            System.Text.Json.JsonSerializer.Serialize(new { retentionDays = 181, rowVersion = version })));
        Assert.Equal(System.Net.HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, "/api/mynotifications/settings",
            System.Text.Json.JsonSerializer.Serialize(new { generalTechnicalOwnerPersonId = (Guid?)null, retentionDays = 181, rowVersion = version })));
        await using var check = fixture.CreateContext();
        Assert.Equal("181", await check.SystemParameters.Where(value => value.Key == "NotificationsRetentionDays").Select(value => value.Value).SingleAsync());
        await check.SysRoleResourcePermissions.Where(permission => permission.PermissionKey == NotificationAdministrationPermissions.ManageSettings).ExecuteDeleteAsync();
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Get, "/api/mynotifications/settings", ""));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, "/api/mynotifications/settings",
            System.Text.Json.JsonSerializer.Serialize(new { generalTechnicalOwnerPersonId = (Guid?)null, retentionDays = 182, rowVersion = version })));
        Assert.Equal("181", await check.SystemParameters.Where(value => value.Key == "NotificationsRetentionDays").Select(value => value.Value).SingleAsync());
    }

    [Fact]
    public async Task ReopeningKeepsTheRequestApproversEvenAfterThePolicyWasRemoved()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var policy = new AccessGovernancePolicy { Code = "REOPEN", Name = "Flujo original", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = users[0].PublicId }] };
        db.AccessGovernancePolicies.Add(policy); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "REOPEN", RemediationType = "ManualReview", Status = "PendingApproval", RequiredApprovalCount = 1, GovernancePolicyIds = policy.PublicId.ToString("D"), Justification = "Revisión solicitada por el área" };
        db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        task.Status = "Cancelled"; await db.SaveChangesAsync();
        db.AccessGovernancePolicies.Remove(policy); await db.SaveChangesAsync();
        var service = new SATAxis.Infrastructure.Services.AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new Actor(users[1]));
        await service.ReopenByInternalIdAsync(task.Id, "Reabrir la misma solicitud");
        var current = await db.ApprovalWorkflows.SingleAsync(value => value.IsCurrent);
        Assert.Equal("Pending", current.Status); Assert.Equal(users[0].PublicId, Assert.Single(current.Levels).UserId);
        Assert.Equal(2, await db.ApprovalWorkflows.CountAsync());
    }

    [Fact]
    public async Task SeparateVerificationFailureNotifiesTheRequesterAndConfirmedCancellationHasPriority()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var task = new AccessRemediationTask { TaskNumber = "VERIFY", Status = "VerificationPending", ExecutedAt = DateTimeOffset.UtcNow.AddMinutes(-1), CreatedBySysUserId = users[0].Id };
        db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        db.ExecutionQueueItems.Add(new() { JobType = ExecutionQueueTypes.AccessRemediationObservation, EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            RequestedBySysUserId = users[1].Id, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow, ResultJson = "{\"status\":\"Failed\"}" });
        await db.SaveChangesAsync();
        var notice = await db.UserNotifications.Include(value => value.Occurrence).SingleAsync();
        Assert.Equal(users[0].Id, notice.RecipientSysUserId); Assert.Equal("AccessVerificationResult", notice.Occurrence.Kind);
        Assert.Equal("Error", notice.Occurrence.Severity); Assert.Equal(task.PublicId, notice.Occurrence.SourceId);
        db.ExecutionQueueItems.Add(new() { JobType = ExecutionQueueTypes.ReportGeneration, Status = "Cancelled", FinishedAt = DateTimeOffset.UtcNow,
            RequestedBySysUserId = users[0].Id, ResultJson = "{\"status\":\"Failed\",\"warningCount\":1}" });
        await db.SaveChangesAsync();
        var cancellation = await db.NotificationOccurrences.SingleAsync(value => value.Kind == "ProcessResult");
        Assert.EndsWith("cancelado", cancellation.Title); Assert.Equal("Warning", cancellation.Severity);
    }

    [Fact]
    public async Task HttpPersonalAuthorizationBlocksOtherInboxesEvenForAnAdministratorAndInactiveSessions()
    {
        Actor? actor = null;
        await using var fixture = new PartialUpdateSqlFixture { ConfigureServices = services =>
            services.AddScoped<IUserNotificationCenterService>(provider => new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), actor!)) };
        await fixture.InitializeAsync();
        SysUser[] users; Guid noticeId;
        await using (var db = fixture.CreateContext())
        {
            users = await UsersAsync(db); actor = new Actor(users[0]);
            await new NotificationPublisher(db).PublishAsync(Occurrence("private-http"), [users[0].Id], "Prueba", default); await db.SaveChangesAsync();
            noticeId = await db.UserNotifications.Select(value => value.PublicId).SingleAsync();
        }
        await fixture.StartAsync(provider => new MyNotificationsController(provider.GetRequiredService<IUserNotificationCenterService>()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(System.Net.HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Get, $"/api/mynotifications/{noticeId:D}", ""));
        actor = new Actor(users[1]);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Get, $"/api/mynotifications/{noticeId:D}", ""));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Post, $"/api/mynotifications/{noticeId:D}/read", "{\"value\":true}"));
        await using (var db = fixture.CreateContext()) { (await db.SysUsers.SingleAsync(value => value.Id == users[1].Id)).IsActive = false; await db.SaveChangesAsync(); }
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Get, "/api/mynotifications/summary", ""));
    }

    [Fact]
    public async Task ConfigurationUsesTheVersionOfTheWholeParameterSetAndRejectsStaleWrites()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0]; var center = Center(db, user);
        db.SysRoleResourcePermissions.Add(new() { SysRoleId = await db.SysRoles.Select(role => role.Id).SingleAsync(), PermissionKey = NotificationAdministrationPermissions.ManageSettings });
        await db.SaveChangesAsync();
        var original = await center.GetSettingsAsync(default);
        var saved = await center.SaveSettingsAsync(new() { GeneralTechnicalOwnerPersonId = null, RetentionDays = 181, RowVersion = Convert.FromBase64String(original.RowVersion) }, default);
        Assert.Equal(181, saved.RetentionDays); Assert.NotEqual(original.RowVersion, saved.RowVersion);
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => center.SaveSettingsAsync(
            new() { GeneralTechnicalOwnerPersonId = null, RetentionDays = 182, RowVersion = Convert.FromBase64String(original.RowVersion) }, default));
        Assert.Equal(181, (await center.GetSettingsAsync(default)).RetentionDays);
    }

    [Fact]
    public async Task ConcreteRoleUsesItsSpecificPolicyWithoutItsPermissionPolicyAndFallsBackToGeneral()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "POLICY", Name = "Plataforma" }; db.TechnicalPlatforms.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "POLICY", Name = "Conexión", Type = "SqlServer", TechnicalPlatformId = platform.Id }; db.TechnicalConnections.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "POLICY", Name = "Conector", TechnicalConnectionId = connection.Id }; db.Connectors.Add(connector);
        var app = new BusinessApplication { Code = "PAYROLL", Name = "Nómina" }; db.BusinessApplications.Add(app);
        var role = new TechnicalRole { Code = "PAYROLL", Name = "Operador de Nómina" }; db.TechnicalRoles.Add(role); await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource { Code = "PAYROLL", TechnicalConnectionId = connection.Id, BusinessApplicationId = app.Id }; db.TechnicalAccessResources.Add(resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "PAYROLL", Name = "Liquidar", ConnectorId = connector.Id, BusinessApplicationId = app.Id, TechnicalAccessResourceId = resource.Id }; db.TechnicalPermissions.Add(permission); await db.SaveChangesAsync();
        db.TechnicalRolePermissions.Add(new() { TechnicalRoleId = role.Id, TechnicalPermissionId = permission.Id });
        var general = new AccessGovernancePolicy { Code = "GENERAL", Name = "General", Status = "Active" };
        var specific = new AccessGovernancePolicy { Code = "ROLE", Name = "Rol", TechnicalRoleId = role.Id, Status = "Active" };
        var child = new AccessGovernancePolicy { Code = "PERMISSION", Name = "Permiso", TechnicalPermissionId = permission.Id, Status = "Active", RequiresEvidence = true };
        db.AccessGovernancePolicies.AddRange(general, specific, child); await db.SaveChangesAsync();
        var service = new AccessGovernancePolicyService(db);
        var resolvedRole = await service.ResolveForTechnicalRoleAsync(role.PublicId, "Grant");
        Assert.Equal(specific.PublicId, Assert.Single(resolvedRole.PolicyIds)); Assert.False(resolvedRole.RequiresJustification); Assert.False(resolvedRole.RequiresEvidence);
        Assert.Equal(child.PublicId, Assert.Single((await service.ResolveForTechnicalPermissionAsync(permission.PublicId, "Grant")).PolicyIds));
        specific.Status = "Inactive"; await db.SaveChangesAsync();
        Assert.Equal(general.PublicId, Assert.Single((await service.ResolveForTechnicalRoleAsync(role.PublicId, "Grant")).PolicyIds));
        specific.Status = "Active";
        db.AccessGovernancePolicies.Add(new() { Code = "AMBIGUOUS", Name = "Ambigua", TechnicalRoleId = role.Id, Status = "Active" }); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveForTechnicalRoleAsync(role.PublicId, "Grant"));
    }

    [Fact]
    public async Task FrozenLevelsSurvivePolicyChangesAndCancellationClosesPendingApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var policy = new ActionGovernancePolicy { Code = "FROZEN", Name = "Flujo", EntityType = nameof(Person), OperationType = "Delete", ExecutionMode = "Governed", Status = "Inactive", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = users[0].PublicId }] };
        db.ActionGovernancePolicies.Add(policy); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, EntityType = nameof(Person), OperationType = "Delete", Status = "Paused", RequestedBySysUserId = users[1].Id,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { requiredApprovalCount = 1, approvalLevels = policy.ApprovalLevels }) };
        db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        policy.ApprovalLevels = [new() { UserId = users[1].PublicId }]; await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(users[0].PublicId, Assert.Single(workflow.Levels).UserId);
        queue.Status = "Cancelled"; queue.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal("Cancelled", workflow.Status); Assert.NotNull(workflow.ResolvedAt);
        Assert.False(await new ApprovalWorkflowService(db).CanDecideAsync("Model", queue.PublicId, users[0].Id, default));
    }

    [Fact]
    public async Task ConnectorOwnersCombineAndGeneralFallbackIsUsedOnlyWhenNobodyCanReceive()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var users = await UsersAsync(db);
        var people = new[] { new Person { EmployeeNumber = "OWNER1", FirstName = "Ana", LastName = "Uno" }, new Person { EmployeeNumber = "OWNER2", FirstName = "Luis", LastName = "Dos" }, new Person { EmployeeNumber = "GENERAL", FirstName = "General", LastName = "Tres" } };
        db.Persons.AddRange(people); await db.SaveChangesAsync();
        users[0].PersonId = people[0].Id; users[1].PersonId = people[1].Id;
        var general = new SysUser { Username = "general", Email = "general@example.invalid", PersonId = people[2].Id, IsActive = true };
        db.SysUsers.Add(general); await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = general.Id, SysRoleId = await db.SysRoles.Select(role => role.Id).SingleAsync() });
        db.SystemParameters.Add(new() { Key = UserNotificationCenterService.GeneralOwnerKey, Value = people[2].PublicId.ToString("D") });
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", TechnicalOwnerPersonId = people[1].Id };
        db.TechnicalPlatforms.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONNECTION", Name = "Conexión", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.TechnicalConnections.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id, TechnicalOwnerPersonId = people[0].Id };
        db.Connectors.Add(connector); await db.SaveChangesAsync();
        var publisher = new NotificationPublisher(db);
        Assert.Equal(users.Select(user => user.Id).Order(), (await publisher.TechnicalRecipientsAsync(connector.Id, default)).Order());
        var run = new ConnectorRun { ConnectorId = connector.Id, TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id,
            RunNumber = "FAILED-1", Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
        db.ConnectorRuns.Add(run); await db.SaveChangesAsync();
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        Assert.All(await db.UserNotifications.ToArrayAsync(), notice => Assert.Contains("Responsable técnico", notice.ReceiptReason));
        run.Summary = "Actualización sin evento nuevo"; await db.SaveChangesAsync();
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        users[0].IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(users[1].Id, Assert.Single(await publisher.TechnicalRecipientsAsync(connector.Id, default)));
        users[1].IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(general.Id, Assert.Single(await publisher.TechnicalRecipientsAsync(connector.Id, default)));
        general.IsActive = false; await db.SaveChangesAsync();
        Assert.Empty(await publisher.TechnicalRecipientsAsync(connector.Id, default));
        users[0].IsActive = true; await db.SaveChangesAsync();
        var historicalId = await db.UserNotifications.Where(value => value.RecipientSysUserId == users[0].Id).Select(value => value.PublicId).SingleAsync();
        connector.IsDeleted = true; await db.SaveChangesAsync();
        var logicalHistory = await Center(db, users[0]).DetailAsync(historicalId, default);
        Assert.NotNull(logicalHistory); Assert.True(logicalHistory.Notification.ResourceDeleted); Assert.Contains("FAILED-1", logicalHistory.Notification.Summary);
        db.ConnectorRuns.Remove(run); db.Connectors.Remove(connector); await db.SaveChangesAsync();
        var physicalHistory = await Center(db, users[0]).DetailAsync(historicalId, default);
        Assert.NotNull(physicalHistory); Assert.True(physicalHistory.Notification.ResourceDeleted); Assert.Equal(logicalHistory.Notification.Summary, physicalHistory.Notification.Summary);
    }

    [Fact]
    public async Task ScheduledReportNotifiesEveryCompletionOnlyToExplicitEligibleRecipients()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        users[1].IsActive = false;
        var job = new ScheduledJob { Code = "REPORT", Name = "Reporte diario", JobType = "Report", NotificationRecipientUserIds = users.Select(user => user.PublicId).ToList() };
        db.ScheduledJobs.Add(job); await db.SaveChangesAsync();
        for (var index = 0; index < 2; index++)
        {
            var queue = new ExecutionQueueItem { EntityType = nameof(ScheduledJob), EntityId = job.Id, JobType = ExecutionQueueTypes.ScheduledJob, Status = "Completed", FinishedAt = DateTimeOffset.UtcNow };
            db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        }
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        Assert.All(await db.UserNotifications.ToArrayAsync(), notice => Assert.Equal(users[0].Id, notice.RecipientSysUserId));
        users[0].IsActive = false; await db.SaveChangesAsync();
        db.ExecutionQueueItems.Add(new() { EntityType = nameof(ScheduledJob), EntityId = job.Id, JobType = ExecutionQueueTypes.ScheduledJob, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        Assert.Equal(3, await db.NotificationOccurrences.CountAsync());
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task SelectedCustomRoleUsesCanonicalHttpAndCurrentPermissionRevocationIsEnforced(bool scoped)
    {
        SysUser? selectedUser = null;
        Actor? actor = null;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services =>
            {
                services.AddScoped(provider => new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), actor!));
                services.AddScoped<IUserNotificationCenterService>(provider => provider.GetRequiredService<UserNotificationCenterService>());
                services.AddScoped<IChangeTaskAuthorization>(provider => new ChangeTaskAuthorization(provider.GetRequiredService<SataxisDbContext>(), actor!));
            }
        };
        await fixture.InitializeAsync();
        Guid queueId, noticeId;
        await using (var db = fixture.CreateContext())
        {
            var users = await UsersAsync(db); selectedUser = users[0]; actor = new Actor(selectedUser, ["SELECTED_APPROVER"]);
            db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(value => value.SysUserId == selectedUser.Id).ToArrayAsync());
            var role = new SysRole { Code = "SELECTED_APPROVER", Name = "Aprobador seleccionado", IsActive = true,
                SysMenuPermissionsJson = scoped
                    ? """{"version":3,"permissions":[{"menuKey":"access-change-approve","view":false,"create":false,"edit":false,"delete":false,"decide":true}]}"""
                    : """{"permissions":[{"menuKey":"access-change-tasks","view":true},{"menuKey":"access-change-approve","view":true}]}""" };
            db.SysRoles.Add(role); await db.SaveChangesAsync();
            db.SysUserRoles.Add(new() { SysRoleId = role.Id, SysUserId = selectedUser.Id }); await db.SaveChangesAsync();
            var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, EntityType = nameof(Person), OperationType = "Delete",
                Status = "Paused", RequestedBySysUserId = users[1].Id, CreatedBySysUserId = users[1].Id,
                PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { requiredApprovalCount = 1, allowRequesterSelfApproval = false,
                    approvalLevels = new[] { new ApprovalLevelDefinition { UserId = selectedUser.PublicId } } }) };
            db.ExecutionQueueItems.Add(item); await db.SaveChangesAsync(); queueId = item.PublicId;
            noticeId = await db.UserNotifications.Where(x => x.RecipientSysUserId == selectedUser.Id
                && x.Occurrence.Kind == "ApprovalPending").Select(x => x.PublicId).SingleAsync();
            var center = new UserNotificationCenterService(db, actor);
            var detail = await center.DetailAsync(noticeId, default);
            Assert.NotNull(detail);
            Assert.True(detail.Notification.CanApprove);
            Assert.Equal(!scoped, detail.CanOpenOrigin);
        }
        await fixture.StartAsync(provider => new AccessChangeTasksController(new AccessChangeTaskApplicationService(provider.GetRequiredService<SataxisDbContext>(), actor!), null!));
        fixture.SetRole("SELECTED_APPROVER");
        Assert.Equal(scoped ? System.Net.HttpStatusCode.Forbidden : System.Net.HttpStatusCode.OK,
            await fixture.SendAsync(HttpMethod.Get, $"/api/accesschangetasks/{queueId:D}", ""));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, "/api/accesschangetasks/apply", "{}"));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, "/api/accesschangetasks/schedule", "{}"));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, $"/api/accesschangetasks/{queueId:D}/retrydispatch", "{}"));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, $"/api/accesschangetasks/{queueId:D}/revert", "{}"));
        Assert.Equal(System.Net.HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, $"/api/accesschangetasks/{queueId:D}/approve", "{\"comment\":\"Revisado\"}"));
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal("Approved", await db.ApprovalWorkflows.Select(value => value.Status).SingleAsync());
            var decided = await new UserNotificationCenterService(db, actor!).SetStateAsync(noticeId, true, false, default);
            Assert.NotNull(decided);
            db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(value => value.SysUserId == selectedUser.Id).ToArrayAsync()); await db.SaveChangesAsync();
            Assert.Null(await new UserNotificationCenterService(db, actor!).DetailAsync(noticeId, default));
        }
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Get, $"/api/accesschangetasks/{queueId:D}", ""));
    }

    [Fact]
    public async Task PersonalCopiesDeduplicateAndKeepReadAndArchiveState()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var users = await UsersAsync(db);
        var publisher = new NotificationPublisher(db);
        await publisher.PublishAsync(Occurrence("once"), [users[0].Id, users[1].Id, users[0].Id], "Prueba", default);
        await db.SaveChangesAsync();
        var first = await db.UserNotifications.SingleAsync(value => value.RecipientSysUserId == users[0].Id);
        var service = Center(db, users[0]);
        await service.SetStateAsync(first.PublicId, true, false, default);
        await service.SetStateAsync(first.PublicId, true, true, default);
        await publisher.PublishAsync(Occurrence("once"), [users[0].Id, users[1].Id], "Reentrega", default);
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        Assert.True(first.IsRead); Assert.True(first.IsArchived);
        var firstSummary = await service.SummaryAsync(default);
        Assert.Equal(1, firstSummary.TotalCount);
        Assert.Equal(0, firstSummary.InboxCount);
        Assert.Equal(1, firstSummary.ArchivedCount);
        Assert.Equal(0, firstSummary.UnreadCount);
        var secondSummary = await Center(db, users[1]).SummaryAsync(default);
        Assert.Equal(1, secondSummary.TotalCount);
        Assert.Equal(1, secondSummary.InboxCount);
        Assert.Equal(0, secondSummary.ArchivedCount);
        Assert.Equal(1, secondSummary.UnreadCount);
        Assert.Null(await Center(db, users[1]).DetailAsync(first.PublicId, default));
        await service.SetStateAsync(first.PublicId, false, true, default);
        Assert.True(first.IsRead);
    }

    [Fact]
    public async Task CurrentPermissionsHideEveryPersonalQueryAndBulkAction()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        await new NotificationPublisher(db).PublishAsync(Occurrence("permission"), [user.Id], "Prueba", default);
        await db.SaveChangesAsync();
        var id = await db.UserNotifications.Select(value => value.PublicId).SingleAsync();
        db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(value => value.SysUserId == user.Id).ToArrayAsync());
        await db.SaveChangesAsync();
        var service = Center(db, user);
        var summary = await service.SummaryAsync(default);
        Assert.Equal(0, summary.TotalCount);
        Assert.Equal(0, summary.InboxCount);
        Assert.Equal(0, summary.ArchivedCount);
        Assert.Equal(0, summary.UnreadCount);
        Assert.Empty((await service.ListAsync(new(), false, default)).Items);
        Assert.Null(await service.DetailAsync(id, default));
        var result = await service.ApplyBulkAsync(new(Guid.NewGuid(), "Read", [id], null), default);
        Assert.Equal(0, result.Modified);
        Assert.False(await db.UserNotifications.Select(value => value.IsRead).SingleAsync());
    }

    [Fact]
    public async Task BulkFreezesAllMatchesAndReplayDoesNotOverwriteLaterChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        for (var index = 0; index < 67; index++)
            await new NotificationPublisher(db).PublishAsync(Occurrence("bulk:" + index), [user.Id], "Prueba", default);
        await db.SaveChangesAsync();
        var service = Center(db, user);
        var request = new NotificationBulkRequest(Guid.NewGuid(), "Read", null, new NotificationListRequest { Read = "Unread", PageSize = 20 });
        var result = await service.ApplyBulkAsync(request, default);
        Assert.True(result.IsCompleted); Assert.Equal(67, result.Modified);
        var first = await db.UserNotifications.FirstAsync();
        await service.SetStateAsync(first.PublicId, false, false, default);
        await new NotificationPublisher(db).PublishAsync(Occurrence("after-bulk"), [user.Id], "Prueba", default);
        await db.SaveChangesAsync();
        var replay = await service.ApplyBulkAsync(request, default);
        Assert.Equal(result, replay);
        var summary = await service.SummaryAsync(default);
        Assert.Equal(68, summary.TotalCount);
        Assert.Equal(68, summary.InboxCount);
        Assert.Equal(0, summary.ArchivedCount);
        Assert.Equal(2, summary.UnreadCount);
    }

    [Fact]
    public async Task BulkSelectionAppliesEveryMatchExceptExplicitExclusions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        for (var index = 0; index < 5; index++)
            await new NotificationPublisher(db).PublishAsync(Occurrence("bulk-exclusion:" + index), [user.Id], "Prueba", default);
        await db.SaveChangesAsync();
        var excludedId = await db.UserNotifications.OrderBy(value => value.Id).Select(value => value.PublicId).FirstAsync();
        var service = Center(db, user);

        var result = await service.ApplyBulkAsync(new(
            Guid.NewGuid(),
            "Read",
            null,
            new NotificationSelectionRequest { Read = "Unread" },
            [excludedId]), default);

        Assert.True(result.IsCompleted);
        Assert.Equal(4, result.Selected);
        Assert.Equal(4, result.Modified);
        Assert.False(await db.UserNotifications.Where(value => value.PublicId == excludedId).Select(value => value.IsRead).SingleAsync());
        Assert.Equal(4, await db.UserNotifications.CountAsync(value => value.IsRead));
    }

    [Fact]
    public async Task BulkCanMarkAnExplicitSelectionAsUnread()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        await new NotificationPublisher(db).PublishAsync(Occurrence("bulk-unread:first"), [user.Id], "Prueba", default);
        await new NotificationPublisher(db).PublishAsync(Occurrence("bulk-unread:second"), [user.Id], "Prueba", default);
        await db.SaveChangesAsync();
        var service = Center(db, user);
        var ids = await db.UserNotifications.OrderBy(value => value.Id).Select(value => value.PublicId).ToArrayAsync();

        var read = await service.ApplyBulkAsync(new(Guid.NewGuid(), "Read", ids, null), default);
        Assert.True(read.IsCompleted);
        Assert.Equal(2, read.Modified);

        var unread = await service.ApplyBulkAsync(new(Guid.NewGuid(), "Unread", [ids[0]], null), default);
        Assert.True(unread.IsCompleted);
        Assert.Equal(1, unread.Modified);
        var states = await db.UserNotifications.OrderBy(value => value.Id).Select(value => value.IsRead).ToArrayAsync();
        Assert.Equal(new[] { false, true }, states);
        Assert.Equal(1, (await service.SummaryAsync(default)).UnreadCount);
    }

    [Fact]
    public async Task ActionRequiredFilterTracksTheCurrentWorkflowWithoutRewritingTheHistoricalEvent()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        await new NotificationPublisher(db).PublishAsync(Occurrence("non-actionable-result"), [user.Id], "Solicitante", default);
        var source = new ExecutionQueueItem { Status = "Paused", PayloadJson = "{}" };
        db.Add(source); await db.SaveChangesAsync();
        var workflow = new ApprovalWorkflow
        {
            SourceType = "Model",
            SourceId = source.PublicId,
            Title = "Solicitud pendiente",
            Levels = [new() { UserId = user.PublicId, Label = user.DisplayName }]
        };
        db.ApprovalWorkflows.Add(workflow);
        await db.SaveChangesAsync();

        var service = Center(db, user);
        var actionable = await service.ListAsync(new() { RequiresAction = true }, false, default);
        var pending = Assert.Single(actionable.Items);
        Assert.True(pending.RequiresAction);
        Assert.True(pending.CanApprove);
        Assert.True(pending.CanReject);
        Assert.Equal("ApprovalPending", pending.Kind);
        Assert.Equal("Attention", pending.Severity);
        Assert.Equal(1, (await service.SummaryAsync(default)).ActionRequiredCount);
        Assert.Single((await service.ListAsync(new() { Kind = "ApprovalPending" }, false, default)).Items);
        Assert.Single((await service.ListAsync(new() { Severity = "Attention" }, false, default)).Items);
        var processResult = Assert.Single((await service.ListAsync(new() { Kind = "ProcessResult", Severity = "Information" }, false, default)).Items);
        Assert.Equal("ProcessResult", processResult.Kind);

        workflow.Status = "Approved";
        workflow.ResolvedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        Assert.Empty((await service.ListAsync(new() { RequiresAction = true }, false, default)).Items);
        Assert.Equal(0, (await service.SummaryAsync(default)).ActionRequiredCount);
        var history = (await service.ListAsync(new(), false, default)).Items;
        var historical = Assert.Single(history.Where(item => item.Kind == "ApprovalPending"));
        Assert.Contains(history, item => item.Kind == "ProcessResult" && !item.RequiresAction);
        Assert.False(historical.RequiresAction);
        Assert.False(historical.CanApprove);
        Assert.False(historical.CanReject);
        Assert.Equal("ApprovalPending", historical.Kind);
        Assert.Equal("Attention", historical.Severity);
    }

    [Fact]
    public async Task DynamicGroupMembershipAddsPendingNoticeAndOnePersonCannotApproveTwoLevels()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var users = await UsersAsync(db);
        var group = new SysGroup { Code = "APPROVERS", Name = "Aprobadores", IsActive = true };
        db.SysGroups.Add(group); await db.SaveChangesAsync();
        db.SysUserGroups.Add(new SysUserGroup { SysGroupId = group.Id, SysUserId = users[0].Id });
        await db.SaveChangesAsync();
        var source = new ExecutionQueueItem { Status = "Paused", PayloadJson = "{}" };
        db.Add(source); await db.SaveChangesAsync();
        var workflow = new ApprovalWorkflow { SourceType = "Model", SourceId = source.PublicId, Title = "Solicitud", Levels = [new() { GroupId = group.PublicId, Label = "Aprobadores" }, new() { GroupId = group.PublicId, Label = "Aprobadores" }] };
        db.ApprovalWorkflows.Add(workflow); await db.SaveChangesAsync();
        Assert.Single(await db.UserNotifications.ToArrayAsync());
        db.SysUserGroups.Add(new SysUserGroup { SysGroupId = group.Id, SysUserId = users[1].Id });
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.UserNotifications.CountAsync());
        await new ApprovalWorkflowService(db).DecideAsync("Model", workflow.SourceId, new Actor(users[0]), true, "Nivel uno", default);
        await db.SaveChangesAsync();
        Assert.Equal(2, workflow.CurrentLevel);
        Assert.False(await new ApprovalWorkflowService(db).CanDecideAsync("Model", workflow.SourceId, users[0].Id, default));
        Assert.True(await new ApprovalWorkflowService(db).CanDecideAsync("Model", workflow.SourceId, users[1].Id, default));
        await new ApprovalWorkflowService(db).DecideAsync("Model", workflow.SourceId, new Actor(users[1]), true, "Nivel dos", default);
        await db.SaveChangesAsync();
        Assert.Equal("Approved", workflow.Status);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [Fact]
    public async Task SimultaneousDecisionsCommitOnlyOnePersonForTheLevel()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long workflowId; Guid sourceId; SysUser[] users;
        await using (var db = fixture.CreateContext())
        {
            users = await UsersAsync(db);
            var group = new SysGroup { Code = "CONCURRENT", Name = "Aprobadores", IsActive = true };
            db.SysGroups.Add(group); await db.SaveChangesAsync();
            db.SysUserGroups.AddRange(users.Select(user => new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id }));
            await db.SaveChangesAsync();
            var source = new ExecutionQueueItem { Status = "Paused", PayloadJson = "{}" };
            db.Add(source); await db.SaveChangesAsync();
            var workflow = new ApprovalWorkflow { SourceType = "Model", SourceId = source.PublicId, Levels = [new() { GroupId = group.PublicId, Label = group.Name }] };
            db.ApprovalWorkflows.Add(workflow); await db.SaveChangesAsync();
            workflowId = workflow.Id; sourceId = workflow.SourceId;
        }
        await using var one = fixture.CreateContext();
        await using var two = fixture.CreateContext();
        await new ApprovalWorkflowService(one).DecideAsync("Model", sourceId, new Actor(users[0]), true, "Primero", default);
        await new ApprovalWorkflowService(two).DecideAsync("Model", sourceId, new Actor(users[1]), true, "Segundo", default);
        await one.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => two.SaveChangesAsync());
        await using var check = fixture.CreateContext();
        Assert.Single(await check.ApprovalWorkflowDecisions.Where(value => value.ApprovalWorkflowId == workflowId).ToArrayAsync());
    }

    [Fact]
    public async Task BusinessSaveFailureRollsBackTheNoticeAndRetentionProtectsUnreadAndPending()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        SysUser user;
        await using (var db = fixture.CreateContext())
        {
            user = (await UsersAsync(db))[0];
            await new NotificationPublisher(db).PublishAsync(Occurrence("rollback"), [user.Id], "Prueba", default);
            db.ExecutionQueueItemLogs.Add(new() { ExecutionQueueItemId = long.MaxValue, Message = "Fallo de FK controlado", Level = "Error" });
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.IsType<DbUpdateException>(error.InnerException);
        }
        await using var check = fixture.CreateContext();
        Assert.Empty(await check.UserNotifications.ToArrayAsync());
        var old = DateTimeOffset.UtcNow.AddDays(-181);
        var oldRead = Occurrence("read-old"); oldRead.OccurredAt = old;
        var oldUnread = Occurrence("unread-old"); oldUnread.OccurredAt = old;
        await new NotificationPublisher(check).PublishAsync(oldRead, [user.Id], "Prueba", default);
        await new NotificationPublisher(check).PublishAsync(oldUnread, [user.Id], "Prueba", default);
        await check.SaveChangesAsync();
        var read = await check.UserNotifications.Include(value => value.Occurrence).SingleAsync(value => value.Occurrence.EventKey == "read-old");
        read.IsRead = true; read.ReadAt = old; await check.SaveChangesAsync();
        var source = new ExecutionQueueItem { Status = "Paused", PayloadJson = "{}" };
        check.Add(source); await check.SaveChangesAsync();
        var pendingWorkflow = new ApprovalWorkflow { SourceType = "Model", SourceId = source.PublicId, Levels = [new() { UserId = user.PublicId, Label = "Aprobador" }] };
        check.ApprovalWorkflows.Add(pendingWorkflow); await check.SaveChangesAsync();
        var pending = await check.UserNotifications.Include(value => value.Occurrence).SingleAsync(value => value.Occurrence.Kind == "ApprovalPending");
        pending.Occurrence.OccurredAt = old; pending.IsRead = true; pending.ReadAt = old; await check.SaveChangesAsync();
        Assert.Equal(1, await new NotificationRetentionService(check).PurgeAsync(default));
        Assert.Equal(2, await check.UserNotifications.CountAsync());
        pendingWorkflow.Status = "Approved"; pendingWorkflow.ResolvedAt = DateTimeOffset.UtcNow; await check.SaveChangesAsync();
        Assert.Equal(0, await new NotificationRetentionService(check).PurgeAsync(default));
        pendingWorkflow.ResolvedAt = old; await check.SaveChangesAsync();
        Assert.Equal(1, await new NotificationRetentionService(check).PurgeAsync(default));
        Assert.Equal("unread-old", await check.UserNotifications.Select(value => value.Occurrence.EventKey).SingleAsync());
    }

    private static NotificationOccurrence Occurrence(string key) => new() { EventKey = key, Kind = "ProcessResult", Title = "Proceso finalizado", Summary = "Resultado confirmado", OccurredAt = DateTimeOffset.UtcNow, SourceType = "Execution", SourceId = Guid.NewGuid(), PermissionModule = "access-change-tasks" };
    private static UserNotificationCenterService Center(SataxisDbContext db, SysUser user) => new(db, new Actor(user));
    private static async Task<SysUser[]> UsersAsync(SataxisDbContext db)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var users = new[] { new SysUser { Username = "ana", Email = "ana@example.invalid", DisplayName = "Ana", IsActive = true }, new SysUser { Username = "luis", Email = "luis@example.invalid", DisplayName = "Luis", IsActive = true } };
        db.SysRoles.Add(role); db.SysUsers.AddRange(users); await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(users.Select(user => new SysUserRole { SysRoleId = role.Id, SysUserId = user.Id }));
        await db.SaveChangesAsync(); return users;
    }
    private sealed class Actor(SysUser user, IReadOnlyList<string>? roles = null) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => roles ?? [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de notificaciones";
        public string CorrelationId => "notificaciones";
        public string RequestPath => "/api/mynotifications";
        public string HttpMethod => "POST";
    }
}
