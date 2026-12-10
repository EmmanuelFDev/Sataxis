using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class SecurityAndChangeTaskPendingOperationsTests
{
    [Fact]
    public async Task MembershipChangesAppearAtBothExactEndpointsAndKeepIndependentRequests()
    {
        await using var db = Database();
        await VerifySecurity(db);
    }

    [Fact]
    public async Task AssignmentsFromGroupsAndRolesAppearAtUsersAndGroupsWithoutInheritedPropagation()
    {
        await using var db = Database();
        await VerifyReverseSecurity(db);
    }

    [Fact]
    public async Task ACompletedRequestKeepsItsRealDescendantsWithoutDuplicatingTheRequest()
    {
        await using var db = Database();
        await VerifyTasks(db);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlSecurityAndTaskPendingProjectionKeepsExactMembershipsAndNativeKinds()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await VerifySecurity(db);
        await VerifyReverseSecurity(db);
        await VerifyTasks(db);
    }

    private static async Task VerifySecurity(SataxisDbContext db)
    {
        var user = new SysUser { Username = "pending-user", Email = "pending-user@example.test", DisplayName = "Usuario" };
        var left = new SysGroup { Code = "PENDING-G1", Name = "Grupo origen", GroupSource = SysGroupSources.Internal };
        var right = new SysGroup { Code = "PENDING-G2", Name = "Grupo destino", GroupSource = SysGroupSources.Internal };
        var external = new SysGroup { Code = "PENDING-AD", Name = "Directorio", GroupSource = SysGroupSources.ActiveDirectory };
        var first = new SysRole { Code = "PENDING-R1", Name = "Rol origen" };
        var second = new SysRole { Code = "PENDING-R2", Name = "Rol destino" };
        var foreign = new SysRole { Code = "PENDING-R3", Name = "Rol ajeno" };
        db.AddRange(user, left, right, external, first, second, foreign); await db.SaveChangesAsync();
        var before = new { SysGroupIds = new[] { left.PublicId }, SysRoleIds = new[] { first.PublicId } };
        var after = new { SysGroupIds = new[] { right.PublicId }, SysRoleIds = new[] { second.PublicId } };
        var request = await Proposal(db, user, before, after);
        var independent = await Proposal(db, user, before, after);
        var rename = await Proposal(db, user, before, before);
        foreach (var group in new[] { left, right })
        {
            var state = Assert.Single(await States(db, group));
            Assert.Empty(state.GovernedOperations); Assert.Equal(2, state.PendingOperations.Count);
            Assert.Contains(state.PendingOperations, task => task.TaskId == request.PublicId);
            Assert.DoesNotContain(state.PendingOperations, task => task.TaskId == rename.PublicId);
            Assert.All(state.PendingOperations, task => Assert.Contains(user.Username, task.ElementLabel));
        }
        foreach (var role in new[] { first, second }) Assert.Equal(2, Assert.Single(await States(db, role)).PendingOperations.Count);
        Assert.Empty(await States(db, foreign));
        var directoryAttempt = await Proposal(db, user, new { SysGroupIds = Array.Empty<Guid>() }, new { SysGroupIds = new[] { external.PublicId } });
        Assert.Empty(await States(db, external));
        directoryAttempt.Status = ExecutionQueueStatuses.Cancelled;
        var roleChange = await Proposal(db, right, new { SysRoleIds = new[] { first.PublicId } }, new { SysRoleIds = new[] { second.PublicId } });
        Assert.Contains(Assert.Single(await States(db, second)).PendingOperations, task => task.TaskId == roleChange.PublicId);
        var ownRoleEdit = await Proposal(db, second, new { SysMenuPermissionsJson = "{}" }, new { SysMenuPermissionsJson = "{changed:true}" });
        Assert.DoesNotContain(Assert.Single(await States(db, left)).PendingOperations, task => task.TaskId == ownRoleEdit.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, user)).PendingOperations, task => task.TaskId == ownRoleEdit.PublicId);

        var audit = new ReadOnlyAudit();
        var catalog = new SysSecurityCatalogService(new EfApplicationDataSession(db), audit);
        var groupRow = await catalog.GetGroupAsync(left.PublicId);
        Assert.NotNull(groupRow); Assert.Empty(groupRow.GovernedOperations); Assert.Equal(2, groupRow.PendingOperations.Count);
        Assert.False(groupRow.DeletionPending);
        var roleRow = await catalog.GetRoleAsync(second.PublicId);
        Assert.NotNull(roleRow); Assert.Single(roleRow.GovernedOperations); Assert.Equal(4, roleRow.PendingOperations.Count);
        Assert.DoesNotContain("Password", JsonSerializer.Serialize(groupRow.PendingOperations), StringComparison.OrdinalIgnoreCase);
        request.Status = ExecutionQueueStatuses.Cancelled; independent.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync(); Assert.Empty(await States(db, left));
        var preserved = new { GroupCount = 1, DirectRoleCount = 1, IsDeleted = false };
        var deletion = await Proposal(db, user, preserved, new { GroupCount = 1, DirectRoleCount = 1, IsDeleted = true });
        deletion.OperationType = ExecutionOperationTypes.Delete; await db.SaveChangesAsync();
        Assert.Empty(await States(db, left));
        Assert.False(EntityPendingOperationSummaryQuery.Supports(nameof(ActionGovernancePolicy)));
        Assert.False(EntityPendingOperationSummaryQuery.Supports(nameof(AccessGovernancePolicy)));
    }

    private static async Task VerifyReverseSecurity(SataxisDbContext db)
    {
        var oldUser = new SysUser { Username = "reverse-old", Email = "reverse-old@example.test" };
        var newUser = new SysUser { Username = "reverse-new", Email = "reverse-new@example.test" };
        var unrelated = new SysUser { Username = "reverse-other", Email = "reverse-other@example.test" };
        var left = new SysGroup { Code = "REVERSE-G1", Name = "Grupo origen", GroupSource = SysGroupSources.Internal };
        var right = new SysGroup { Code = "REVERSE-G2", Name = "Grupo destino", GroupSource = SysGroupSources.Internal };
        var external = new SysGroup { Code = "REVERSE-AD", Name = "Grupo AD", GroupSource = SysGroupSources.ActiveDirectory };
        var role = new SysRole { Code = "REVERSE-R1", Name = "Rol administrado" };
        db.AddRange(oldUser, newUser, unrelated, left, right, external, role); await db.SaveChangesAsync();
        var groupRequest = await Proposal(db, left, new { SysUserIds = new[] { oldUser.PublicId } },
            new { SysUserIds = new[] { newUser.PublicId } });
        var roleRequest = await Proposal(db, role,
            new { SysUserIds = new[] { oldUser.PublicId }, SysGroupIds = new[] { left.PublicId } },
            new { SysUserIds = new[] { newUser.PublicId }, SysGroupIds = new[] { right.PublicId, external.PublicId } });
        var rename = await Proposal(db, right, new { SysUserIds = new[] { newUser.PublicId }, Name = "Antes" },
            new { SysUserIds = new[] { newUser.PublicId }, Name = "Después" });
        var invalidDirectoryMembership = await Proposal(db, unrelated, new { SysGroupIds = Array.Empty<Guid>() },
            new { SysGroupIds = new[] { external.PublicId } });
        foreach (var user in new[] { oldUser, newUser })
        {
            var state = Assert.Single(await States(db, user));
            Assert.Empty(state.GovernedOperations);
            Assert.Equal(2, state.PendingOperations.Count);
            Assert.Contains(state.PendingOperations, task => task.TaskId == groupRequest.PublicId && task.ElementTypeLabel == "Grupo del Sistema");
            Assert.Contains(state.PendingOperations, task => task.TaskId == roleRequest.PublicId && task.ElementTypeLabel == "Rol del Sistema");
            Assert.DoesNotContain(state.PendingOperations, task => task.TaskId == rename.PublicId);
        }
        foreach (var group in new[] { left, right, external })
        {
            var state = Assert.Single(await States(db, group));
            Assert.Contains(state.PendingOperations, task => task.TaskId == roleRequest.PublicId);
            Assert.DoesNotContain(state.PendingOperations, task => task.TaskId == invalidDirectoryMembership.PublicId);
        }
        Assert.DoesNotContain(Assert.Single(await States(db, unrelated)).PendingOperations,
            task => task.TaskId == groupRequest.PublicId || task.TaskId == roleRequest.PublicId);
        groupRequest.Status = ExecutionQueueStatuses.Cancelled; roleRequest.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        Assert.Empty(await States(db, oldUser)); Assert.Empty(await States(db, newUser));
        Assert.Empty(await States(db, external));
    }

    private static async Task VerifyTasks(SataxisDbContext db)
    {
        var root = new ExecutionQueueItem { EntityType = nameof(TechnicalRole), EntityId = 901, JobType = ExecutionQueueTypes.RoleModelApplication,
            Status = ExecutionQueueStatuses.Completed, OperationType = ExecutionOperationTypes.UpdateAttributes, ResultJson = "{\"applied\":true}" };
        db.Add(root); await db.SaveChangesAsync();
        var access = new AccessRemediationTask { TaskNumber = "PENDING-ACCESS", Status = AccessRemediationStatuses.Failed,
            RemediationType = "ManualGrant", RequiredApprovalCount = 0 };
        db.Add(access); await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, EntityType = nameof(AccessRemediationTask), EntityId = access.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed };
        db.Add(child); await db.SaveChangesAsync();
        var model = await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default);
        var operation = Assert.Single(model[root.Id]);
        Assert.Equal(root.PublicId, operation.TaskId); Assert.Equal(1, operation.ChildSummary.Failed);
        Assert.DoesNotContain(model[root.Id], task => task.TaskId == child.PublicId);
        var native = await IndependentAccessOperationSummaryQuery.LoadAsync(db, nameof(AccessRemediationTask),
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [access.Id] = [] }, default);
        var nativeOperation = Assert.Single(native[access.Id]);
        Assert.Equal(access.PublicId, nativeOperation.TaskId); Assert.Equal("AccessRemediationTask", nativeOperation.TaskKind);
        child.Status = ExecutionQueueStatuses.Completed; access.Status = AccessRemediationStatuses.Verified;
        await db.SaveChangesAsync();
        Assert.Empty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default))[root.Id]);
        Assert.Empty(await IndependentAccessOperationSummaryQuery.LoadAsync(db, nameof(AccessRemediationTask),
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [access.Id] = [] }, default));
    }

    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("SecurityPending_" + Guid.NewGuid().ToString("N")).Options);
    private static Task<IReadOnlyList<GovernedEntityStateDto>> States<T>(SataxisDbContext db, T entity) where T : PublicEntity
        => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<T>(db, typeof(T).Name, [entity.PublicId]);
    private static async Task<ExecutionQueueItem> Proposal<T>(SataxisDbContext db, T entity, object before, object after) where T : PublicEntity
    {
        var task = new ExecutionQueueItem { EntityType = typeof(T).Name, EntityId = entity.Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
            Status = ExecutionQueueStatuses.Paused, OperationType = ExecutionOperationTypes.UpdateSystemAssignments };
        db.Add(task); await db.SaveChangesAsync();
        db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = task.Id, EntityType = task.EntityType, EntityId = entity.Id,
            BeforeJson = JsonSerializer.Serialize(before), AfterJson = JsonSerializer.Serialize(after) });
        await db.SaveChangesAsync(); return task;
    }
    private sealed class ReadOnlyAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null,
            string? category = null, string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("La consulta de pendientes no debe escribir auditoría.");
    }
}
