using System.Security.Claims;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using System.Reflection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Api.Hubs;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class GovernedOperationsRealtimeNotifierTests
{
    [Theory]
    [InlineData(ExecutionQueueTypes.AccessRemediationExecution, false, true)]
    [InlineData(ExecutionQueueTypes.AccessRemediationObservation, false, true)]
    [InlineData(ExecutionQueueTypes.GrantPermission, false, true)]
    [InlineData(ExecutionQueueTypes.RevokePermission, false, true)]
    [InlineData(ExecutionQueueTypes.ConnectorRead, false, true)]
    [InlineData(ExecutionQueueTypes.AccessModelPersonReconciliation, false, true)]
    [InlineData(ExecutionQueueTypes.CertificationCampaign, false, true)]
    [InlineData(CertificationCampaignQueueJobTypes.Execute, false, true)]
    [InlineData(CertificationCampaignQueueJobTypes.RetryFailedSources, false, true)]
    [InlineData(CertificationCampaignQueueJobTypes.RemediateRun, false, true)]
    [InlineData(ExecutionQueueTypes.ReportGeneration, true, true)]
    [InlineData(ExecutionQueueTypes.ReportGeneration, false, true)]
    [InlineData(ExecutionQueueTypes.ScheduledJob, false, true)]
    public async Task AccessAndCertificationJobsRefreshCurrentAccessWithoutQueueMonitorSubscribers(
        string jobType, bool hasParent, bool expectedRefresh)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        long? parentId = null;
        if (hasParent)
        {
            var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration };
            db.Add(parent);
            await db.SaveChangesAsync();
            parentId = parent.Id;
        }
        var queue = new ExecutionQueueService(db);
        await queue.EnqueueAsync(new EnqueueExecutionRequest(jobType, InternalParentExecutionQueueItemId: parentId));
        var item = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == jobType && x.Id != parentId);
        item.EntityType = ModelActionExecutionPolicies.PersonEntityType;
        // Una referencia no resoluble no debe descartar los avisos de la operación.
        item.EntityId = 12345;
        item.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var batch = await queue.RealtimeChangesAsync(0);
        Assert.Contains(batch.Items, x => x.JobType == jobType && x.Status == ExecutionQueueStatuses.Completed);
        var transport = DispatchProxy.Create<IExecutionQueueService, QueueChangesProxy>();
        var proxy = (QueueChangesProxy)(object)transport;
        proxy.Batch = batch with { HasMore = true };
        using var services = new ServiceCollection()
            .AddScoped(_ => transport)
            .AddScoped<IGovernedEntityStateQueryService, EmptyGovernedEntityStateQueryService>()
            .BuildServiceProvider();
        var client = new CapturingClientProxy();
        var clients = new CapturingHubClients(client);
        var notifier = CreateNotifier(new FakeHubContext(clients));
        var subscribers = new ExecutionQueueRealtimeSubscribers();
        Assert.False(subscribers.HasSubscribers);
        using var publisher = new ExecutionQueueRealtimePublisher(services,
            new FakeExecutionHubContext(new CapturingHubClients(new CapturingClientProxy())), notifier,
            subscribers, new ConfigurationBuilder().Build(), NullLogger<ExecutionQueueRealtimePublisher>.Instance);
        await publisher.StartAsync(CancellationToken.None);
        try
        {
            await proxy.Drained.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            await publisher.StopAsync(CancellationToken.None);
        }
        if (expectedRefresh)
        {
            Assert.Equal("prueba", Assert.Single(clients.ConnectionsRequested));
            var message = Assert.Single(client.Messages);
            Assert.Equal("governedOperationsDelta", message.Method);
            var delta = Assert.IsType<GovernedOperationsDeltaDto>(Assert.Single(message.Arguments));
            Assert.NotEmpty(delta.Changes);
            Assert.NotEqual(Guid.Empty, delta.StreamId);
            Assert.All(delta.Changes, change => Assert.Null(change.EntityId));
        }
        else
            Assert.Empty(client.Messages);
    }

    [Fact]
    public void QueueChangesRejectUnaddressableEntitiesWithoutThrowing()
    {
        var item = QueueItem(entityType: string.Empty);

        var converted = ExecutionQueueRealtimePublisher.TryToGovernedRealtimeChange(item, null, out var change);

        Assert.False(converted);
        Assert.Null(change);
    }

    [Theory]
    [InlineData("AgileTribe", "Tribe")]
    [InlineData("AgileSquad", "Squad")]
    [InlineData("AgileChapter", "Chapter")]
    [InlineData("AgileGuild", "Guild")]
    public void QueueChangesNormalizeAgileEntityDiscriminants(
        string sourceEntityType,
        string expectedEntityType)
    {
        var item = QueueItem(sourceEntityType);

        var entityId = Guid.NewGuid();
        var converted = ExecutionQueueRealtimePublisher.TryToGovernedRealtimeChange(item, entityId, out var change);

        Assert.True(converted);
        Assert.NotNull(change);
        Assert.Equal(expectedEntityType, change.EntityType);
        Assert.Equal(entityId, change.EntityId);
    }

    [Fact]
    public void QueueChangesPreserveTheRootAndEachAffectedChild()
    {
        var root = QueueItem(nameof(Person)) with
        {
            Id = 10,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            ParentExecutionQueueItemId = null
        };
        var child = QueueItem(nameof(Account)) with
        {
            Id = 11,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = ExecutionOperationTypes.AssignIdentity,
            ParentExecutionQueueItemId = root.Id,
            Status = ExecutionQueueStatuses.Completed
        };

        var selected = ExecutionQueueRealtimePublisher.SelectGovernedRealtimeItems([root, child, child]);

        Assert.Equal(new[] { root.Id, child.Id }, selected.Select(item => item.Id));
        Assert.Contains(selected, item => item.EntityType == nameof(Account));
    }

    [Fact]
    public void AncestorRepublishedForAChildResultOnlyChangesItsOperationalState()
    {
        var root = QueueItem(nameof(Person)) with
        {
            Status = ExecutionQueueStatuses.Completed,
            OperationType = ExecutionOperationTypes.AssignRelation
        };

        var converted = ExecutionQueueRealtimePublisher.TryToGovernedRealtimeChange(
            root, Guid.NewGuid(), directlyChanged: false, out var change);

        Assert.True(converted);
        Assert.NotNull(change);
        Assert.Equal(GovernedOperationRealtimeChangeKinds.OperationalState, change.ChangeKind);
    }

    [Fact]
    public async Task PublishesSafeMonotonicTypedDeltasToTheAuthorizedConnection()
    {
        var client = new CapturingClientProxy();
        var clients = new CapturingHubClients(client);
        var notifier = CreateNotifier(new FakeHubContext(clients));

        await notifier.PublishRowChangedAsync("Person", Guid.NewGuid());
        await notifier.PublishRowChangedAsync("Person", Guid.NewGuid());

        Assert.Equal(["prueba", "prueba"], clients.ConnectionsRequested);
        Assert.Equal(2, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
        var first = Assert.IsType<GovernedOperationsDeltaDto>(Assert.Single(client.Messages[0].Arguments));
        var second = Assert.IsType<GovernedOperationsDeltaDto>(Assert.Single(client.Messages[1].Arguments));
        Assert.True(second.Cursor > first.Cursor);
        Assert.All(first.Changes, change => Assert.Equal(GovernedOperationRealtimeChangeKinds.RowChanged, change.ChangeKind));
    }

    [Fact]
    public async Task PublishesSafeMonotonicNotificationWakeUpEventsWithoutPayloadData()
    {
        var client = new CapturingClientProxy();
        var clients = new CapturingHubClients(client);
        var notifier = new NotificationRealtimeNotifier(
            new FakeHubContext(clients),
            NullLogger<NotificationRealtimeNotifier>.Instance);

        await notifier.PublishAsync();
        await notifier.PublishAsync();

        Assert.Equal(["governed-operations", "governed-operations"], clients.GroupsRequested);
        Assert.Equal(2, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("notificationsChanged", message.Method));
        var first = Assert.IsType<NotificationsChangedDto>(Assert.Single(client.Messages[0].Arguments));
        var second = Assert.IsType<NotificationsChangedDto>(Assert.Single(client.Messages[1].Arguments));
        Assert.True(second.Cursor > first.Cursor);
    }

    [Fact]
    public async Task RealtimeFailureDoesNotChangeTheAlreadyCommittedMutationResult()
    {
        var client = new CapturingClientProxy
        {
            Failure = new InvalidOperationException("Canal no disponible")
        };
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));

        await notifier.PublishRowChangedAsync("Person", Guid.NewGuid());

        Assert.Equal(1, client.Attempts);
    }

    [Fact]
    public async Task AgileStructureMutationsPublishWakeUpEventsEvenWithoutAQueueTransition()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var service = DispatchProxy.Create<IAgileEnterpriseService, AgileEnterpriseServiceProxy>();
        var model = StructureModel();
        ((AgileEnterpriseServiceProxy)(object)service).Model = model;
        var controller = new AgileEnterpriseController(service, realtime: notifier);

        await controller.CreateStructure("tribes", AgileStructureUpdateContract.FromModel(model), CancellationToken.None);
        await controller.UpdateTribe(model.Id, PutAgileTribeRequest.From(model), CancellationToken.None);
        await controller.DeleteStructure("tribes", model.Id, "Prueba de aviso", CancellationToken.None);

        Assert.Equal(3, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
    }

    [Fact]
    public async Task AgileRoleMutationsPublishWakeUpEvents()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var service = DispatchProxy.Create<IAgileEnterpriseService, AgileEnterpriseServiceProxy>();
        var role = RoleModel();
        ((AgileEnterpriseServiceProxy)(object)service).Role = role;
        var controller = new AgileGovernanceController(null!, service, null!, null!, null!, realtime: notifier);

        await controller.CreateRoleModel(
            new SaveAgileRoleModelRequest(role.Code, role.Name, role.Description, role.Status, role.ValidFrom, role.ValidTo),
            CancellationToken.None);
        await controller.DeleteRoleModel(role.Id, "Prueba de aviso", CancellationToken.None);

        Assert.Equal(2, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
    }

    [Fact]
    public async Task AgileStructureRoleConfigurationMutationsPublishWakeUpEvents()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var service = DispatchProxy.Create<IAgileEnterpriseService, AgileEnterpriseServiceProxy>();
        var configuration = StructureRoleConfiguration();
        ((AgileEnterpriseServiceProxy)(object)service).Configuration = configuration;
        var controller = new AgileEnterpriseController(service, realtime: notifier);

        await controller.AddStructureRoleConfiguration(
            new SaveAgileStructureRoleConfigurationRequest(
                configuration.StructureType,
                configuration.StructureId,
                configuration.AgileRoleId,
                configuration.ValidFrom,
                configuration.ValidTo,
                configuration.TechnicalRoleIds,
                configuration.TechnicalPermissionIds,
                "Prueba de aviso"),
            CancellationToken.None);
        await controller.RemoveStructureRoleConfiguration(
            configuration.Id,
            "Prueba de aviso",
            CancellationToken.None,
            configuration.RowVersion);

        Assert.Equal(2, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
    }

    [Fact]
    public async Task PersonAgileRoleAssignmentMutationsPublishWakeUpEvents()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var service = DispatchProxy.Create<IAgileEnterpriseService, AgileEnterpriseServiceProxy>();
        var assignment = PersonAgileRoleAssignment();
        ((AgileEnterpriseServiceProxy)(object)service).Assignment = assignment;
        var controller = new AgileEnterpriseController(service, realtime: notifier);

        await controller.CreatePersonAgileRoleAssignment(
            new SavePersonAgileRoleAssignmentRequest(
                assignment.PersonId,
                assignment.StructureType,
                assignment.StructureId,
                assignment.AgileRoleId,
                assignment.AssignmentMode,
                assignment.ValidFrom,
                assignment.ValidTo,
                "Prueba de aviso"),
            CancellationToken.None);
        await controller.RemovePersonAgileRoleAssignment(
            assignment.Id,
            "Prueba de aviso",
            CancellationToken.None,
            assignment.RowVersion);

        Assert.Equal(2, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
    }

    [Fact]
    public async Task OperationalCatalogDeletesPublishWakeUpEvents()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var scheduledJobs = DispatchProxy.Create<IScheduledJobService, OperationalCatalogServiceProxy>();
        var reports = DispatchProxy.Create<IReportService, OperationalCatalogServiceProxy>();
        var scheduledController = new ScheduledJobsController(
            null!, null!, scheduledJobs, null!, realtime: notifier);
        var reportsController = new ReportsController(
            null!, reports, null!, null!, realtime: notifier);

        await scheduledController.Delete(Guid.NewGuid(), CancellationToken.None);
        await reportsController.Delete(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(2, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
    }

    [Fact]
    public async Task CertificationCampaignDeletePublishesWakeUpEvent()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var campaigns = DispatchProxy.Create<ICertificationCampaignApplicationService, CertificationCampaignServiceProxy>();
        var controller = new CertificationCampaignOperationsController(campaigns, null!, notifier);

        await controller.DeleteCampaign(Guid.NewGuid(), CancellationToken.None);

        var message = Assert.Single(client.Messages);
        Assert.Equal("governedOperationsDelta", message.Method);
    }

    [Fact]
    public async Task AccessPolicyExceptionPublishesWakeUpButUnavailableSoDStaysHidden()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var exceptions = DispatchProxy.Create<IAccessPolicyExceptionLifecycleService, GovernedCatalogLifecycleProxy>();
        var rules = DispatchProxy.Create<ISoDRuleLifecycleService, GovernedCatalogLifecycleProxy>();
        var exceptionController = new AccessPolicyExceptionsController(
            null!, null!, exceptions, null!, notifier);
        var ruleController = new SoDRulesController(
            null!, null!, rules, null!, null!, realtime: notifier);

        await exceptionController.Delete(Guid.NewGuid(), CancellationToken.None);
        Assert.Equal("governedOperationsDelta", Assert.Single(client.Messages).Method);

        await ruleController.Delete(Guid.NewGuid(), CancellationToken.None);
        Assert.Single(client.Messages);
    }

    [Fact]
    public async Task SystemSecurityDeletesPublishWakeUpEvents()
    {
        var client = new CapturingClientProxy();
        var notifier = CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
        var users = DispatchProxy.Create<ISysUserSecurityAssignmentService, SystemSecurityLifecycleProxy>();
        var catalog = DispatchProxy.Create<ISysSecurityCatalogService, SystemSecurityLifecycleProxy>();
        var usersController = new SysUsersController(users, null!, null!, realtime: notifier);
        var groupsController = new SysGroupsController(catalog, null!, null!, realtime: notifier);
        var rolesController = new SysRolesController(catalog, null!, null!, realtime: notifier);

        await usersController.Delete(Guid.NewGuid(), CancellationToken.None);
        await groupsController.Delete(Guid.NewGuid(), CancellationToken.None);
        await rolesController.Delete(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(3, client.Messages.Count);
        Assert.All(client.Messages, message => Assert.Equal("governedOperationsDelta", message.Method));
    }

    [Fact]
    public async Task SecurityRootCreationsRefreshGovernedOperationsAndNotifications()
    {
        var client = new CapturingClientProxy();
        var hub = new FakeHubContext(new CapturingHubClients(client));
        var notifier = CreateNotifier(hub,
            new NotificationRealtimeNotifier(hub, NullLogger<NotificationRealtimeNotifier>.Instance));
        var catalog = DispatchProxy.Create<ISysSecurityCatalogService, SystemSecurityLifecycleProxy>();
        var groups = new SysGroupsController(catalog, null!, null!, realtime: notifier);
        var roles = new SysRolesController(catalog, null!, null!, realtime: notifier);

        var group = await groups.Create(new SaveSysGroupRequest("GRUPO", "Grupo", "", "Local", "", true), CancellationToken.None);
        var role = await roles.Create(new SaveSysRoleRequest("ROL", "Rol", "", "{}", true), CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedAtActionResult>(group.Result);
        Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedAtActionResult>(role.Result);
        Assert.Equal(2, client.Messages.Count(x => x.Method == "governedOperationsDelta"));
        Assert.Equal(2, client.Messages.Count(x => x.Method == "notificationsChanged"));
    }

    private static AgileStructureModel StructureModel() => new(
        Guid.NewGuid(), "Tribe", "TR-AVISO", "Tribe de aviso", "", "", "Activo",
        null, null, null, "", Guid.NewGuid(), "Responsable", null, "", null, "",
        null, "", null, "", 0, 0, 0, Convert.ToBase64String(new byte[8]),
        1, null, 2, null, null, null, null);

    private static AgileRoleModelReadModel RoleModel() => new(
        Guid.NewGuid(), "ROLE-AVISO", "Rol Agile de aviso", "", "Activo",
        null, null, 0, [], [], 1)
    {
        RowVersion = Convert.ToBase64String(new byte[8])
    };

    private static AgileStructureRoleConfigurationItem StructureRoleConfiguration() => new(
        Guid.NewGuid(), Guid.NewGuid(), "ROLE-CONFIG", "Rol configurado", "Chapter",
        Guid.NewGuid(), "Chapter configurado", null, null, "Activo", [], [], 0,
        Guid.NewGuid(), "Queued", 1)
    {
        RowVersion = Convert.ToBase64String(new byte[8])
    };

    private static PersonAgileRoleAssignmentItem PersonAgileRoleAssignment() => new(
        Guid.NewGuid(), Guid.NewGuid(), "Persona de aviso", "P-AVISO", "", "", "",
        "Permanente", "Chapter", Guid.NewGuid(), "Chapter de aviso", Guid.NewGuid(),
        "ROLE-AVISO", "Rol de aviso", null, null, null, null, null, "", "",
        "Activo", 0, 0, 0, Guid.NewGuid(), "Queued", 1)
    {
        RowVersion = Convert.ToBase64String(new byte[8])
    };

    private static ExecutionQueueItemDto QueueItem(string entityType) => new(
        1,
        Guid.NewGuid(),
        "default",
        ExecutionQueueTypes.FormalOrganizationLifecycle,
        ExecutionOperationTypes.UpdateAttributes,
        1,
        ExecutionQueueStatuses.Running,
        "Normal",
        100,
        "{}",
        "Prueba",
        entityType,
        1,
        1,
        null,
        null,
        "correlación-prueba",
        DateTimeOffset.UtcNow,
        null,
        null,
        null,
        string.Empty,
        0,
        1,
        null,
        0,
        0,
        1,
        string.Empty,
        null,
        string.Empty,
        string.Empty,
        null,
        false,
        null,
        string.Empty,
        false,
        null,
        string.Empty,
        "{}",
        string.Empty);

    internal static GovernedOperationsRealtimeNotifier Capture(out List<(string Method, object?[] Arguments)> messages)
    {
        var client = new CapturingClientProxy();
        messages = client.Messages;
        return CreateNotifier(new FakeHubContext(new CapturingHubClients(client)));
    }

    private static GovernedOperationsRealtimeNotifier CreateNotifier(IHubContext<GovernedOperationsHub> hub,
        NotificationRealtimeNotifier? notifications = null, IReadOnlyList<string>? grants = null)
    {
        var connections = new GovernedOperationsRealtimeConnections();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, SysRoleCodes.SuperAdministrator)], "Prueba"));
        connections.Add("prueba", CurrentSysUserService.ForConnection(principal));
        var resolver = new FixedConnectionPermissions(grants ?? ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator).ToArray());
        var services = new ServiceCollection().AddSingleton<IResourcePermissionEvaluator>(resolver).BuildServiceProvider();
        return new(hub, NullLogger<GovernedOperationsRealtimeNotifier>.Instance, notifications,
            connections, services.GetRequiredService<IServiceScopeFactory>());
    }

    [Fact]
    public async Task AConnectionReceivesOnlyAuthorizedResourcesAndKeepsItsOwnCursor()
    {
        var client = new CapturingClientProxy();
        var clients = new CapturingHubClients(client);
        var notifier = CreateNotifier(new FakeHubContext(clients), grants: [PositionPermissions.Read]);
        var id = Guid.NewGuid();
        await notifier.PublishRowChangedAsync("Person", Guid.NewGuid());
        await notifier.PublishAsync([
            GovernedOperationRealtimeChangeDto.RowChanged(Guid.NewGuid(), "Position", id),
            GovernedOperationRealtimeChangeDto.RowChanged("Person", Guid.NewGuid())]);

        var delta = Assert.IsType<GovernedOperationsDeltaDto>(Assert.Single(Assert.Single(client.Messages).Arguments));
        Assert.Equal(1, delta.Cursor);
        var change = Assert.Single(delta.Changes);
        Assert.Equal("Position", change.EntityType);
        Assert.Equal(id, change.EntityId);
        Assert.Null(change.OperationId);
        Assert.Empty(clients.GroupsRequested);
    }

    private sealed class FixedConnectionPermissions(IReadOnlyList<string> keys) : IResourcePermissionEvaluator
    {
        public Task<IReadOnlyList<string>> ReadCurrentAsync(CancellationToken ct) => Task.FromResult(keys);
        public Task<IReadOnlyList<string>> ReadForSessionAsync(ICurrentSysUserService actor, CancellationToken ct) => Task.FromResult(keys);
        public Task RequireAsync(IEnumerable<string> permissions, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FakeHubContext(IHubClients clients) : IHubContext<GovernedOperationsHub>
    {
        public IHubClients Clients { get; } = clients;
        public IGroupManager Groups { get; } = new FakeGroupManager();
    }

    private sealed class FakeExecutionHubContext(IHubClients clients) : IHubContext<ExecutionQueueHub>
    {
        public IHubClients Clients { get; } = clients;
        public IGroupManager Groups { get; } = new FakeGroupManager();
    }

    private class QueueChangesProxy : DispatchProxy
    {
        public ExecutionQueueRealtimeBatchDto Batch { get; set; } = new(0, false, [], [], []);
        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _delivered;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IExecutionQueueService.RealtimeChangesAsync))
                throw new NotSupportedException("La prueba sólo admite consultas de cambios de la cola.");
            if (!_delivered)
            {
                _delivered = true;
                return Task.FromResult(Batch);
            }
            Drained.TrySetResult();
            return Task.FromResult(new ExecutionQueueRealtimeBatchDto(Batch.Cursor, false, [], [], []));
        }
    }

    private sealed class CapturingHubClients(IClientProxy client) : IHubClients
    {
        public List<string> GroupsRequested { get; } = [];
        public List<string> ConnectionsRequested { get; } = [];
        public IClientProxy All => client;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => client;
        public IClientProxy Client(string connectionId)
        {
            ConnectionsRequested.Add(connectionId);
            return client;
        }
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => client;
        public IClientProxy Group(string groupName)
        {
            GroupsRequested.Add(groupName);
            return client;
        }
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => client;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => client;
        public IClientProxy User(string userId) => client;
        public IClientProxy Users(IReadOnlyList<string> userIds) => client;
    }

    private sealed class CapturingClientProxy : IClientProxy
    {
        public List<(string Method, object?[] Arguments)> Messages { get; } = [];
        public Exception? Failure { get; init; }
        public int Attempts { get; private set; }

        public Task SendCoreAsync(
            string method,
            object?[] args,
            CancellationToken cancellationToken = default
        )
        {
            Attempts++;
            if (Failure is not null)
            {
                throw Failure;
            }
            Messages.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeGroupManager : IGroupManager
    {
        public Task AddToGroupAsync(
            string connectionId,
            string groupName,
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;

        public Task RemoveFromGroupAsync(
            string connectionId,
            string groupName,
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;
    }

    private sealed class EmptyGovernedEntityStateQueryService : IGovernedEntityStateQueryService
    {
        public Task<IReadOnlyDictionary<long, Guid>?> ResolvePublicIdsAsync(
            string entityType,
            IReadOnlyCollection<long> entityIds,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<long, Guid>?>(new Dictionary<long, Guid>());

        public Task<IReadOnlyList<GovernedEntityStateDto>?> GetManyAsync(
            string entityType,
            IReadOnlyCollection<Guid> entityIds,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<GovernedEntityStateDto>?>([]);

        public Task<GovernedEntityStateDto?> GetAsync(
            string entityType,
            Guid entityId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<GovernedEntityStateDto?>(null);
    }

    private class AgileEnterpriseServiceProxy : DispatchProxy
    {
        public AgileStructureModel Model { get; set; } = null!;
        public AgileRoleModelReadModel Role { get; set; } = null!;
        public AgileStructureRoleConfigurationItem Configuration { get; set; } = null!;
        public PersonAgileRoleAssignmentItem Assignment { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            nameof(IAgileEnterpriseService.GetStructureAsync) => Task.FromResult<AgileStructureModel?>(Model),
            nameof(IAgileEnterpriseService.SaveStructureAsync) => Task.FromResult(Model),
            nameof(IAgileEnterpriseService.DeleteStructureAsync) => Task.CompletedTask,
            nameof(IAgileEnterpriseService.SaveRoleModelAsync) => Task.FromResult(Role),
            nameof(IAgileEnterpriseService.DeleteRoleModelAsync) => Task.CompletedTask,
            nameof(IAgileEnterpriseService.AddStructureRoleConfigurationAsync) => Task.FromResult(Configuration),
            nameof(IAgileEnterpriseService.RemoveStructureRoleConfigurationAsync) => Task.CompletedTask,
            nameof(IAgileEnterpriseService.CreatePersonAgileRoleAssignmentAsync) => Task.FromResult(Assignment),
            nameof(IAgileEnterpriseService.RemovePersonAgileRoleAssignmentAsync) => Task.CompletedTask,
            _ => throw new NotSupportedException(targetMethod?.Name)
        };
    }

    private class OperationalCatalogServiceProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            nameof(IScheduledJobService.DeleteAsync) => Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            nameof(IReportService.DeleteDefinitionAsync) => Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            _ => throw new NotSupportedException(targetMethod?.Name)
        };
    }

    private class CertificationCampaignServiceProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            nameof(ICertificationCampaignApplicationService.DeleteCampaignAsync) =>
                Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            _ => throw new NotSupportedException(targetMethod?.Name)
        };
    }

    private class GovernedCatalogLifecycleProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            nameof(IAccessPolicyExceptionLifecycleService.RevokeAsync) =>
                Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            nameof(ISoDRuleLifecycleService.DeleteAsync) =>
                Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            _ => throw new NotSupportedException(targetMethod?.Name)
        };
    }

    private class SystemSecurityLifecycleProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            nameof(ISysSecurityCatalogService.CreateGroupAsync) =>
                Task.FromResult(OperationResult<SysGroupResponse>.Success(new SysGroupResponse(
                    Guid.NewGuid(), "GRUPO", "Grupo", "", "Local", "", false, false) { CreationPending = true })),
            nameof(ISysSecurityCatalogService.CreateRoleAsync) =>
                Task.FromResult(OperationResult<SysRoleResponse>.Success(new SysRoleResponse(
                    Guid.NewGuid(), "ROL", "Rol", "", "{}", false, false) { CreationPending = true })),
            nameof(ISysUserSecurityAssignmentService.DeleteSysUserAsync) =>
                Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            nameof(ISysSecurityCatalogService.DeleteGroupAsync) =>
                Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            nameof(ISysSecurityCatalogService.DeleteRoleAsync) =>
                Task.FromResult(UseCaseResponse.Created(new { id = Guid.NewGuid() })),
            _ => throw new NotSupportedException(targetMethod?.Name)
        };
    }
}
