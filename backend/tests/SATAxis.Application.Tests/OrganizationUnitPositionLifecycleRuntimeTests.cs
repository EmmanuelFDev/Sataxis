using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class OrganizationUnitPositionLifecycleRuntimeTests
{
    [Fact]
    public async Task GovernedDeleteKeepsRowsUntilWorkerAndCapturesCompleteSoftDeleteSnapshot()
    {
        await using var db = CreateDatabase();
        var (pair, link, _) = await SeedPairAsync(db);
        var tasks = new StubAccessChangeTaskService(ActionExecutionModes.Governed);
        var service = new OrganizationUnitPositionLifecycleService(db, new NoOpAuditWriter(), tasks, null!);

        await service.DeleteAsync(pair.PublicId);
        db.ChangeTracker.Clear();

        var storedPair = await db.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == pair.Id);
        var storedLink = await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id);
        Assert.False(storedPair.IsDeleted);
        Assert.False(storedLink.IsDeleted);

        var request = Assert.IsType<PrepareEntityAccessChangeTaskRequest>(tasks.LastRequest);
        Assert.Equal(nameof(OrganizationUnitPosition), request.EntityType);
        Assert.Equal(pair.Id, request.EntityId);
        Assert.Equal(ExecutionQueueTypes.OrganizationUnitPositionLifecycle, request.JobType);
        Assert.Equal(ExecutionOperationTypes.Delete, request.OperationType);

        using var before = JsonDocument.Parse(request.BeforeJson!);
        using var after = JsonDocument.Parse(request.AfterJson!);
        Assert.False(before.RootElement.GetProperty("IsDeleted").GetBoolean());
        Assert.False(before.RootElement.GetProperty("LaborRoles")[0].GetProperty("IsDeleted").GetBoolean());
        Assert.True(after.RootElement.GetProperty("IsDeleted").GetBoolean());
        Assert.True(after.RootElement.GetProperty("LaborRoles")[0].GetProperty("IsDeleted").GetBoolean());
    }

    [Fact]
    public async Task GovernedDeletePersistsQueuedTaskAndSnapshotWithoutApplyingTheDelete()
    {
        await using var db = CreateDatabase();
        var (pair, link, _) = await SeedPairAsync(db);
        var audit = new NoOpAuditWriter();
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new OrganizationUnitPositionLifecycleService(db, audit, tasks, null!);

        await service.DeleteAsync(pair.PublicId);
        db.ChangeTracker.Clear();

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(ExecutionQueueTypes.OrganizationUnitPositionLifecycle, task.JobType);
        Assert.Equal(nameof(OrganizationUnitPosition), task.EntityType);
        Assert.Equal(pair.Id, task.EntityId);
        Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);

        var snapshot = await db.AccessChangeEntitySnapshots.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(task.Id, snapshot.ExecutionQueueItemId);
        using var before = JsonDocument.Parse(snapshot.BeforeJson);
        using var after = JsonDocument.Parse(snapshot.AfterJson);
        Assert.False(before.RootElement.GetProperty("IsDeleted").GetBoolean());
        Assert.True(after.RootElement.GetProperty("IsDeleted").GetBoolean());

        Assert.False((await db.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == pair.Id)).IsDeleted);
        Assert.False((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id)).IsDeleted);
    }

    [Fact]
    public async Task GovernedDeleteQueuesAutomaticallyWhenAccessModelDispatchIsAutomatic()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = WorkerDispatchModes.AutomaticAfterApproval
        });
        await db.SaveChangesAsync();
        var (pair, link, _) = await SeedPairAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new OrganizationUnitPositionLifecycleService(db, new NoOpAuditWriter(), tasks, null!);

        await service.DeleteAsync(pair.PublicId);
        db.ChangeTracker.Clear();

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(ExecutionQueueTypes.OrganizationUnitPositionLifecycle, task.JobType);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using var result = JsonDocument.Parse(task.ResultJson);
        Assert.Equal(
            WorkerDispatchModes.AutomaticAfterApproval,
            result.RootElement.GetProperty("workerDispatch").GetProperty("mode").GetString());
        Assert.Equal(
            WorkerDispatchStatuses.Queued,
            result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
        Assert.False((await db.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == pair.Id)).IsDeleted);
        Assert.False((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id)).IsDeleted);
    }

    [Fact]
    public async Task WorkerDeleteSoftDeletesPairAndContextualLinksWithoutLosingRows()
    {
        await using var db = CreateDatabase();
        var (pair, link, _) = await SeedPairAsync(db);
        var service = new OrganizationUnitPositionLifecycleService(
            db,
            new NoOpAuditWriter(),
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()),
            null!);

        await service.DeleteAsync(pair.PublicId);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDeleteByInternalIdAsync(pair.Id, task.Id);
        db.ChangeTracker.Clear();

        var storedPair = await db.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == pair.Id);
        var storedLinks = await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters()
            .Where(x => x.OrganizationUnitPositionId == pair.Id)
            .ToListAsync();
        Assert.True(storedPair.IsDeleted);
        Assert.Single(storedLinks);
        Assert.Equal(link.Id, storedLinks[0].Id);
        Assert.True(storedLinks[0].IsDeleted);
    }

    [Fact]
    public async Task GovernedContextualRoleSetRemainsEffectiveUntilWorkerAndLaterAdditionCreatesANewRow()
    {
        await using var db = CreateDatabase(); var (pair, link, laborRole) = await SeedPairAsync(db);
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var service = new OrganizationUnitPositionLifecycleService(db, new NoOpAuditWriter(),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), null!);
        await service.SyncLaborRolesAsync(pair.PublicId, new([]) { RowVersion = pair.RowVersion });
        var removalTask = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(nameof(OrganizationUnitPosition), removalTask.EntityType); Assert.Equal(pair.Id, removalTask.EntityId);
        Assert.Equal(ExecutionOperationTypes.UpdateAttributes, removalTask.OperationType);
        Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        var removalAfter = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        removalTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyLaborRoleChangeByInternalIdAsync(pair.Id, removalAfter, removalTask.Id)).Status);
        Assert.Empty(await db.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.True((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        removalTask.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        pair = await db.OrganizationUnitPositions.SingleAsync();
        await service.SyncLaborRolesAsync(pair.PublicId, new([laborRole.PublicId]) { RowVersion = pair.RowVersion });
        var additionTask = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
        var additionAfter = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == additionTask.Id)).AfterJson;
        additionTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyLaborRoleChangeByInternalIdAsync(pair.Id, additionAfter, additionTask.Id)).Status);
        db.ChangeTracker.Clear();
        var replacement = await db.OrganizationUnitPositionLaborRoles.SingleAsync();
        Assert.NotEqual(link.Id, replacement.Id); Assert.False(replacement.IsDeleted);
        Assert.Equal(2, await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().CountAsync());
        Assert.True((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id)).IsDeleted);
    }

    [Fact]
    public async Task EditorSnapshotAndOrganizationTreeExposePendingPairAndContextualRoleOperations()
    {
        await using var db = CreateDatabase();
        var (pair, link, laborRole) = await SeedPairAsync(db);
        var person = new Person
        {
            EmployeeNumber = "EMP-TEST",
            FirstName = "Persona",
            LastName = "Prueba",
            Email = "persona.prueba@example.test",
            EmploymentStatus = "Active"
        };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.Add(new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            IsPrimary = true,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        var pairTask = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.OrganizationUnitPositionLifecycle,
            EntityType = ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
            EntityId = pair.Id,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Queued
        };
        var roleTask = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.OrganizationUnitPositionLifecycle,
            EntityType = ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType,
            EntityId = link.Id,
            OperationType = ExecutionOperationTypes.Delete,
            Status = ExecutionQueueStatuses.Paused
        };
        db.ExecutionQueueItems.AddRange(pairTask, roleTask);
        await db.SaveChangesAsync();

        var service = new OrganizationUnitPositionLifecycleService(
            db,
            new NoOpAuditWriter(),
            new StubAccessChangeTaskService(ActionExecutionModes.Governed),
            null!);
        var organizationUnitPublicId = await db.OrganizationUnits
            .Where(unit => unit.Id == pair.OrganizationUnitId)
            .Select(unit => unit.PublicId)
            .SingleAsync();

        var response = await service.GetEditorSnapshotAsync(organizationUnitPublicId);

        var snapshot = Assert.IsType<OrganizationUnitPositionEditorSnapshotResponse>(response.Value);
        var item = Assert.Single(snapshot.Positions);
        Assert.Equal(pair.PublicId, item.Id);
        Assert.Equal(laborRole.PublicId, Assert.Single(item.LaborRoles).LaborRoleId);
        var pairOperation = Assert.Single(item.GovernedOperations);
        Assert.Equal(pairTask.PublicId, pairOperation.TaskId);
        Assert.True(pairOperation.IsPending);
        var roleItem = Assert.Single(item.LaborRoles);
        var roleOperation = Assert.Single(roleItem.GovernedOperations);
        Assert.Equal(roleTask.PublicId, roleOperation.TaskId);
        Assert.True(roleOperation.IsPending);
        Assert.Equal(roleTask.PublicId, roleItem.DeletionTaskId);

        var tree = new OrganizationTreeApplicationService(
            db,
            new OrganizationTreeAdministrationService(db, null!, null!));
        var treeResponse = await tree.DetailAsync(
            "organizationUnit",
            organizationUnitPublicId,
            "positions");
        using var treeJson = JsonSerializer.SerializeToDocument(treeResponse.Value);
        var treePosition = Assert.Single(treeJson.RootElement.GetProperty("positions").EnumerateArray());
        var treeOperation = Assert.Single(
            treePosition.GetProperty("governedOperations").EnumerateArray());
        Assert.Equal(pairTask.PublicId, treeOperation.GetProperty("TaskId").GetGuid());
        Assert.True(treeOperation.GetProperty("IsPending").GetBoolean());
    }

    [Fact]
    public async Task ContextualRoleNoOpDoesNotCreateAnotherGovernedRequest()
    {
        await using var db = CreateDatabase();
        var (pair, _, laborRole) = await SeedPairAsync(db);
        var tasks = new StubAccessChangeTaskService(ActionExecutionModes.Governed);
        var service = new OrganizationUnitPositionLifecycleService(
            db,
            new NoOpAuditWriter(),
            tasks,
            null!);

        var response = await service.SyncLaborRolesAsync(
            pair.PublicId,
            new SyncOrganizationUnitPositionLaborRolesRequest(new[] { laborRole.PublicId }) { RowVersion = pair.RowVersion });

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.Null(tasks.LastRequest);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task BulkCreateAfterSoftDeleteCreatesANewPairAndNewContextualLink()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (pair, link, laborRole) = await SeedPairAsync(db);
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == pair.OrganizationUnitId);
        db.Add(new ActionGovernancePolicy { Code = "PAIR-CREATE", Name = "Alta inmediata de pareja",
            EntityType = nameof(OrganizationUnit), OperationType = ExecutionOperationTypes.AddPosition,
            ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var unitPublicId = await db.OrganizationUnits
            .Where(x => x.Id == pair.OrganizationUnitId)
            .Select(x => x.PublicId)
            .SingleAsync();
        var positionPublicId = await db.Positions
            .Where(x => x.Id == pair.PositionId)
            .Select(x => x.PublicId)
            .SingleAsync();
        var service = new OrganizationUnitPositionLifecycleService(
            db,
            new NoOpAuditWriter(),
            new StubAccessChangeTaskService(ActionExecutionModes.Immediate),
            null!);

        var deleted = await service.DeleteAsync(pair.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, deleted.Status);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit);
        var writer = new OrganizationUnitPositionLifecycleService(db, audit, tasks, null!);
        var created = await writer.CreateBulkAsync(new BulkCreateOrganizationUnitPositionsRequest(
            unitPublicId,
            new[] { positionPublicId },
            new[] { laborRole.PublicId }));
        Assert.Equal(UseCaseHttpStatus.Created, created.Status);
        Assert.False(Assert.IsType<OrganizationUnitPositionCreateResponse>(created.Value).Saved);
        var request = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(OrganizationUnit));
        request.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await new OrganizationTreeAdministrationService(db, null!, tasks, audit).ApplyModelByInternalTaskIdAsync(request.Id);
        db.ChangeTracker.Clear();

        var pairs = await db.OrganizationUnitPositions.IgnoreQueryFilters()
            .Where(x => x.OrganizationUnitId == pair.OrganizationUnitId && x.PositionId == pair.PositionId)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, pairs.Count);
        Assert.Equal(pair.Id, pairs[0].Id);
        Assert.True(pairs[0].IsDeleted);
        Assert.NotEqual(pair.Id, pairs[1].Id);
        Assert.False(pairs[1].IsDeleted);

        var links = await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == laborRole.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, links.Count);
        Assert.Equal(link.Id, links[0].Id);
        Assert.True(links[0].IsDeleted);
        Assert.Equal(pairs[1].Id, links[1].OrganizationUnitPositionId);
        Assert.False(links[1].IsDeleted);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("organization-unit-position-lifecycle-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static async Task<(OrganizationUnitPosition Pair, OrganizationUnitPositionLaborRole Link, LaborRole LaborRole)> SeedPairAsync(
        SataxisDbContext db)
    {
        var unitType = new OrganizationUnitType
        {
            Code = "OU-TYPE-TEST",
            Name = "Tipo de unidad de prueba",
            Status = "Active"
        };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit
        {
            Code = "OU-TEST",
            Name = "Unidad de prueba",
            OrganizationUnitTypeId = unitType.Id,
            Status = "Active"
        };
        var position = new Position { Code = "POS-TEST", Name = "Posición de prueba" };
        var laborRole = new LaborRole { Code = "LR-TEST", Name = "Rol contextual de prueba" };
        db.AddRange(unit, position, laborRole);
        await db.SaveChangesAsync();

        var pair = new OrganizationUnitPosition
        {
            RowVersion = new byte[8],
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();

        var link = new OrganizationUnitPositionLaborRole
        {
            OrganizationUnitPositionId = pair.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active"
        };
        db.OrganizationUnitPositionLaborRoles.Add(link);
        await db.SaveChangesAsync();
        return (pair, link, laborRole);
    }

    private sealed class StubAccessChangeTaskService(string mode) : IAccessChangeTaskApplicationService
    {
        public PrepareEntityAccessChangeTaskRequest? LastRequest { get; private set; }

        public Task<string> ResolveActionExecutionModeAsync(
            string entityType,
            string operationType,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(mode);
        }

        public Task<UseCaseResponse> PrepareEntityAsync(
            PrepareEntityAccessChangeTaskRequest request,
            CancellationToken cancellationToken = default
        )
        {
            LastRequest = request;
            return Task.FromResult(UseCaseResponse.Created(new { queued = true }));
        }

        public Task<AccessChangeOperationalPage> ListAsync(
            int page,
            int pageSize,
            string? search,
            string? status,
            CancellationToken cancellationToken = default,
            string? sortBy = null,
            string? sortDir = null
        )
        {
            throw new NotSupportedException();
        }

        public Task<AccessChangeOperationalPage> ListAsync(
            int page,
            int pageSize,
            string? search,
            string? status,
            string? entityType,
            CancellationToken cancellationToken = default,
            string? sortBy = null,
            string? sortDir = null,
            long[]? reportEntityIds = null
        )
        {
            return ListAsync(page, pageSize, search, status, cancellationToken, sortBy, sortDir);
        }

        public Task<AccessChangeTaskDto?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<OperationReasonMode> GetGeneralOperationReasonModeAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ActionGovernanceSettingsDto> GetActionGovernanceSettingsAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> UpdateActionGovernanceSettingsAsync(
            PutActionGovernanceSettingsRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> PatchActionGovernanceSettingsAsync(System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ActionGovernancePolicyDto> CreateActionGovernancePolicyAsync(
            SaveActionGovernancePolicyRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> UpdateActionGovernancePolicyAsync(
            Guid policyId,
            PutActionGovernancePolicyRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> PatchActionGovernancePolicyAsync(Guid policyId, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ActionGovernancePolicyDto> ActivateActionGovernancePolicyAsync(
            Guid policyId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<ActionGovernancePolicyDto> DeactivateActionGovernancePolicyAsync(
            Guid policyId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task DeleteActionGovernancePolicyAsync(
            Guid policyId,
            CancellationToken cancellationToken = default,
            string? operationReason = null
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> ApproveAsync(
            Guid taskId,
            AccessChangeApprovalDecisionRequest? request = null,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> RejectAsync(
            Guid taskId,
            AccessChangeApprovalDecisionRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> UpdatePersonByInternalIdAsync(
            long internalPersonId,
            Person person,
            CancellationToken cancellationToken = default,
            IReadOnlyList<string>? requestedProperties = null,
            string? operationReason = null,
            string? linkedUserAction = null,
            bool canManageLinkedUser = false
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> RevertAsync(
            Guid taskId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> ApplyNowAsync(
            AccessChangeTaskSelectionRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> ScheduleAsync(
            ScheduleAccessChangeTaskRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> RetryDispatchAsync(
            Guid taskId,
            CancellationToken cancellationToken = default, string? operationReason = null
        )
        {
            throw new NotSupportedException();
        }
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-ciclo-vida";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "oup-lifecycle-test";
        public string RequestPath => "/tests/organization-unit-positions";
        public string HttpMethod => "DELETE";
    }
}
