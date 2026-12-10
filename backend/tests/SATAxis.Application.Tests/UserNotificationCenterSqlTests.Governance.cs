using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AlternativeApproversCannotBothCompleteTheSameLevel()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var users = await UsersAsync(setup);
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[0],
        [
            new()
            {
                DecisionMode = ApprovalDecisionModes.Any,
                Approvers = users.Select(user => new ApprovalAssigneeDefinition { UserId = user.PublicId }).ToList()
            }
        ], allowSelfApproval: true);
        setup.Add(queue);
        await setup.SaveChangesAsync();

        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var firstWorkflow = await first.ApprovalWorkflows.SingleAsync(x => x.SourceId == queue.PublicId);
        var secondWorkflow = await second.ApprovalWorkflows.SingleAsync(x => x.SourceId == queue.PublicId);
        await PrepareVoteAsync(first, firstWorkflow, users[0]);
        await PrepareVoteAsync(second, secondWorkflow, users[1]);
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

        await using var verify = fixture.CreateContext();
        var workflow = await verify.ApprovalWorkflows.SingleAsync(x => x.SourceId == queue.PublicId);
        var decision = await verify.ApprovalWorkflowDecisions.SingleAsync(x => x.ApprovalWorkflowId == workflow.Id);
        Assert.Equal("Approved", workflow.Status);
        Assert.Equal(users[0].Id, decision.SysUserId);
        Assert.True(await ModelChangeApprovalGate.IsSatisfiedAsync(verify, queue, default));

        async Task PrepareVoteAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, ApprovalWorkflow flow, SysUser user)
        {
            var service = new ApprovalWorkflowService(db);
            var state = await service.DecisionStateAsync(flow, user.Id, default);
            Assert.True(state.CanDecide, state.BlockReason);
            await service.DecideAsync("Model", queue.PublicId, new Actor(user), true, "", default,
                flow.PublicId, 1, Assert.Single(state.ObligationIds), flow.ReportCycleId, Convert.ToBase64String(flow.RowVersion));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryCatalogOperationPublishesItsInitialApprovalInTheSameBusinessSave()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var operations = ModelActionExecutionPolicies.Defaults.ToArray();
        var resourceTypes = operations.Select(operation => operation.EntityType).Distinct()
            .Select(name => db.Model.GetEntityTypes().Single(entity => entity.ClrType.Name == name).ClrType).ToArray();
        Assert.All(resourceTypes, type => Assert.True(typeof(BaseEntity).IsAssignableFrom(type)));
        Assert.All(resourceTypes, type => Assert.True(typeof(PublicEntity).IsAssignableFrom(type)));
        // Matriz del productor común; los recursos y comandos concretos se prueban en sus servicios.
        var queues = operations.Select(operation => ScopedQueue(operation.EntityType, operation.OperationType,
            users[1], [new() { UserId = users[0].PublicId }])).ToArray();
        db.ExecutionQueueItems.AddRange(queues);
        await db.SaveChangesAsync();

        var workflows = await db.ApprovalWorkflows.ToArrayAsync();
        Assert.Equal(operations.Length, workflows.Length);
        Assert.Equal(operations.Select(operation => $"{operation.EntityType}/{operation.OperationType}").Order(),
            workflows.Select(workflow => workflow.OperationType).Order());
        var notices = await db.UserNotifications.Include(notice => notice.Occurrence).ToArrayAsync();
        Assert.Equal(operations.Length, notices.Length);
        Assert.All(notices, notice =>
        {
            Assert.Equal(users[0].Id, notice.RecipientSysUserId);
            Assert.Equal("ApprovalPending", notice.Occurrence.Kind);
            Assert.Equal(1, notice.Occurrence.ApprovalLevel);
            Assert.Contains(workflows, workflow => workflow.PublicId == notice.Occurrence.ApprovalWorkflowId
                && workflow.SourceId == notice.Occurrence.SourceId);
        });
        await db.SaveChangesAsync();
        Assert.Equal(operations.Length, await db.UserNotifications.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangedPendingPayloadCannotReuseTheEligibilityOfThePersistedProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var queue = ScopedQueue(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes,
            users[1], [new() { UserId = users[0].PublicId }]);
        db.Add(queue); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        var payload = JsonNode.Parse(queue.PayloadJson)!.AsObject(); payload["reason"] = "Otra propuesta";
        queue.PayloadJson = payload.ToJsonString();
        Assert.False(await new ApprovalWorkflowService(db).IsEligibleAsync(workflow, users[0].Id, default));
        workflow.IsCurrent = false; workflow.Status = "Superseded";
        await db.SaveChangesAsync();
        var replacement = await db.ApprovalWorkflows.SingleAsync(value => value.IsCurrent);
        Assert.NotEqual(workflow.PublicId, replacement.PublicId);
        Assert.Equal(AccessChangeTaskApprovalState.ComputePayloadHash(queue.PayloadJson), replacement.ProposalHash);
        Assert.Single(await db.UserNotifications.Where(notice => notice.Occurrence.ApprovalWorkflowId == replacement.PublicId).ToArrayAsync());
        Assert.True(await new ApprovalWorkflowService(db).IsEligibleAsync(replacement, users[0].Id, default));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnchangedTrackedPayloadCannotHideAConcurrentPersistedChange()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var queue = ScopedQueue(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes,
            users[1], [new() { UserId = users[0].PublicId }]);
        db.Add(queue); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        await using (var concurrent = fixture.CreateContext())
            await concurrent.ExecutionQueueItems.Where(item => item.Id == queue.Id)
                .ExecuteUpdateAsync(setter => setter.SetProperty(item => item.PayloadJson, "{}"));
        Assert.Equal(EntityState.Unchanged, db.Entry(queue).State);
        Assert.False(await new ApprovalWorkflowService(db).IsEligibleAsync(workflow, users[0].Id, default));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingThePendingSourceBlocksEligibilityBeforeSaving(bool physical)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var queue = ScopedQueue(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes,
            users[1], [new() { UserId = users[0].PublicId }]);
        db.Add(queue); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        if (physical) db.Remove(queue); else queue.IsDeleted = true;
        Assert.False(await new ApprovalWorkflowService(db).IsEligibleAsync(workflow, users[0].Id, default));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopedGroupLevelsNotifyOnlyEligiblePeopleAndKeepTheFirstReceiptState()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var group = new SysGroup { Code = "NIVELES", Name = "Aprobadores", IsActive = true };
        db.Add(group); await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(users.Select(user => new SysUserGroup { SysGroupId = group.Id, SysUserId = user.Id }));
        await db.SaveChangesAsync();
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[1],
            [new() { UserId = users[0].PublicId }, new() { GroupId = group.PublicId }], allowSelfApproval: true);
        db.Add(queue); await db.SaveChangesAsync();
        var first = await db.UserNotifications.Include(notice => notice.Occurrence).SingleAsync();
        Assert.Equal(users[0].Id, first.RecipientSysUserId);
        first.IsRead = true; first.IsArchived = true; await db.SaveChangesAsync();
        var workflow = await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId,
            new Actor(users[0]), true, "Primer nivel", default);
        await db.SaveChangesAsync();
        var second = await db.UserNotifications.Include(notice => notice.Occurrence)
            .SingleAsync(notice => notice.Occurrence.ApprovalLevel == 2);
        Assert.Equal(users[1].Id, second.RecipientSysUserId);
        Assert.True(first.IsRead); Assert.True(first.IsArchived);
        Assert.False(await new ApprovalWorkflowService(db).IsEligibleAsync(workflow, users[0].Id, default));
        await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId,
            new Actor(users[1]), true, "Segundo nivel", default);
        await db.SaveChangesAsync();
        Assert.Single(await db.UserNotifications.Where(notice => notice.Occurrence.Kind == "ApprovalResolved"
            && notice.RecipientSysUserId == users[1].Id).ToArrayAsync());
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedRelationsWithoutPublicIdRemainApprovableFromANewContext()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var company = new Company { Code = "EMP", Name = "Empresa" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        var position = new Position { Code = "POS", Name = "Posición" };
        var laborRole = new LaborRole { Code = "ROL", Name = "Rol" };
        db.AddRange(company, platform, application, position, laborRole); await db.SaveChangesAsync();
        var unitType = new OrganizationUnitType { CompanyId = company.Id, Code = "TIPO", Name = "Tipo" };
        var connection = new TechnicalConnection { TechnicalPlatformId = platform.Id, Code = "CONEX", Name = "Conexión" };
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "cuenta" };
        db.AddRange(unitType, connection, account); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { CompanyId = company.Id, OrganizationUnitTypeId = unitType.Id, Code = "UNIDAD", Name = "Unidad" };
        var connector = new Connector { TechnicalConnectionId = connection.Id, Code = "CONECTOR", Name = "Conector" };
        db.AddRange(unit, connector); await db.SaveChangesAsync();
        var unitPosition = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(unitPosition); await db.SaveChangesAsync();
        BaseEntity[] relations =
        [
            new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = unitPosition.Id, LaborRoleId = laborRole.Id },
            new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id },
            new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id }
        ];
        db.AddRange(relations); await db.SaveChangesAsync();
        foreach (var (relation, operation) in new (BaseEntity Relation, string Operation)[]
        {
            (relations[0], ExecutionOperationTypes.Create),
            (relations[1], ExecutionOperationTypes.AssignRelation),
            (relations[2], ExecutionOperationTypes.Reconcile)
        })
        {
            var queue = ScopedQueue(relation.GetType().Name, operation, users[1], [new() { UserId = users[0].PublicId }]);
            queue.EntityId = relation.Id; db.Add(queue);
        }
        await db.SaveChangesAsync();
        Assert.Equal(relations.Length, await db.UserNotifications.CountAsync());
        await using var fresh = fixture.CreateContext();
        foreach (var workflow in await fresh.ApprovalWorkflows.ToArrayAsync())
        {
            Assert.Null(workflow.ResourceId);
            Assert.True(await new ApprovalWorkflowService(fresh).IsEligibleAsync(workflow, users[0].Id, default));
            workflow.ResourceId = Guid.NewGuid();
            Assert.False(await new ApprovalWorkflowService(fresh).IsEligibleAsync(workflow, users[0].Id, default));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GrantAndRevokeAccessKeepIndependentInitialApprovalNotices()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var policy = new AccessGovernancePolicy { Code = "ACCESO", Name = "Aprobar accesos", Status = "Active", RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = users[0].PublicId }] };
        db.Add(policy); await db.SaveChangesAsync();
        var tasks = new[] { TechnicalPermissionOperationTypes.Grant, TechnicalPermissionOperationTypes.Revoke }
            .Select(operation => new AccessRemediationTask
            {
                TaskNumber = operation, RemediationType = operation, Status = "PendingApproval", CreatedBySysUserId = users[1].Id,
                RequiredApprovalCount = 1, GovernancePolicyIds = policy.PublicId.ToString("D"),
                Justification = "Motivo registrado antes de aprobar"
            }).ToArray();
        db.AddRange(tasks); await db.SaveChangesAsync();
        var notices = await db.UserNotifications.Include(notice => notice.Occurrence).ToArrayAsync();
        Assert.Equal(tasks.Length, notices.Length);
        Assert.All(notices, notice =>
        {
            Assert.Equal(users[0].Id, notice.RecipientSysUserId);
            Assert.Equal("Access", notice.Occurrence.SourceType);
            Assert.Contains(tasks, task => task.PublicId == notice.Occurrence.SourceId);
        });
        Assert.Equal(tasks.Length, notices.Select(notice => notice.Occurrence.ApprovalWorkflowId).Distinct().Count());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopedApprovalReceiptRollsBackWithItsBusinessTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Add(ScopedQueue(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes,
                users[1], [new() { UserId = users[0].PublicId }]));
            await db.SaveChangesAsync();
            Assert.Single(await db.UserNotifications.ToArrayAsync());
            await transaction.RollbackAsync();
        });
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.ApprovalWorkflows.ToArrayAsync());
        Assert.Empty(await verify.NotificationOccurrences.ToArrayAsync());
        Assert.Empty(await verify.UserNotifications.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExistingPendingOccurrenceCanRecoverItsMissingReceiptWithoutRecreatingTheRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long occurrenceId; Guid workflowId; long approverId;
        await using (var db = fixture.CreateContext())
        {
            var users = await UsersAsync(db); approverId = users[0].Id;
            db.Add(ScopedQueue(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes,
                users[1], [new() { UserId = users[0].PublicId }]));
            await db.SaveChangesAsync();
            occurrenceId = (await db.NotificationOccurrences.SingleAsync()).Id;
            workflowId = (await db.ApprovalWorkflows.SingleAsync()).PublicId;
            // Reproduce la ocurrencia pendiente sin entrega que dejó el defecto anterior.
            await db.UserNotifications.ExecuteDeleteAsync();
        }
        await using var fresh = fixture.CreateContext();
        var approver = await fresh.SysUsers.SingleAsync(user => user.Id == approverId);
        approver.LastLoginAt = DateTimeOffset.UtcNow; await fresh.SaveChangesAsync();
        var recovered = await fresh.UserNotifications.SingleAsync();
        Assert.Equal(approverId, recovered.RecipientSysUserId);
        Assert.Equal(occurrenceId, recovered.NotificationOccurrenceId);
        Assert.Equal(workflowId, (await fresh.ApprovalWorkflows.SingleAsync()).PublicId);
        Assert.Single(await fresh.ExecutionQueueItems.ToArrayAsync());
        approver.LastLoginAt = DateTimeOffset.UtcNow.AddSeconds(1); await fresh.SaveChangesAsync();
        Assert.Single(await fresh.UserNotifications.ToArrayAsync());
        Assert.Single(await fresh.NotificationOccurrences.ToArrayAsync());
    }

    private static ExecutionQueueItem ScopedQueue(string entity, string operation, SysUser requester,
        IReadOnlyList<ApprovalLevelDefinition> levels, bool allowSelfApproval = false)
        => new()
        {
            EntityType = entity, OperationType = operation, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Paused, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new
            {
                operationTypes = new[] { operation },
                policyScopes = new[] { new ModelChangePolicyScope(entity, operation) },
                requiredApprovalCount = levels.Count,
                approvalRequirements = new[] { new ModelChangeApprovalRequirement(operation, null, "Política de prueba", null,
                    ActionExecutionModes.Governed, levels.Count, allowSelfApproval, levels, entity) }
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
}
