using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class JointModelApprovalSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("user")]
    [InlineData("group")]
    [InlineData("membership")]
    [InlineData("role")]
    public async Task SecondVoteRechecksPersistedAuthorityAndKeepsTheFirstDecision(string revoked)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, first, position) = await SeedAsync(db);
        var second = await AddApproverAsync(db, "segundo");
        var substitute = await AddApproverAsync(db, "suplente");
        var group = new SysGroup { Code = "NIVEL2", Name = "Nivel dos", IsActive = true };
        db.Add(group);
        await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(new SysUserGroup { SysGroupId = group.Id, SysUserId = second.Id },
            new SysUserGroup { SysGroupId = group.Id, SysUserId = substitute.Id });
        await db.SaveChangesAsync();
        await SetAttributeLevelsAsync(db, [new() { UserId = first.PublicId }, new() { GroupId = group.PublicId }]);
        var task = await RequestAttributesAsync(db, requester, position.PublicId);
        await new AccessChangeTaskApplicationService(db, new Actor(first)).ApproveAsync(task.PublicId, new("Nivel uno"));

        await using var voter = fixture.CreateContext();
        var workflow = await voter.ApprovalWorkflows.SingleAsync();
        var user = await voter.SysUsers.SingleAsync(x => x.Id == second.Id);
        await voter.SysGroups.LoadAsync();
        await voter.SysUserGroups.LoadAsync();
        await voter.SysUserRoles.LoadAsync();
        var service = new ApprovalWorkflowService(voter);
        Assert.True(await service.IsEligibleAsync(workflow, user.Id, default));

        await using var security = fixture.CreateContext();
        var changed = revoked switch
        {
            "group" => await security.SysGroups.Where(x => x.Id == group.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false)),
            "membership" => await security.SysUserGroups.Where(x => x.SysUserId == user.Id && x.SysGroupId == group.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDeleted, true)),
            "role" => await security.SysUserRoles.Where(x => x.SysUserId == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDeleted, true)),
            _ => await security.SysUsers.Where(x => x.Id == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false))
        };
        Assert.Equal(1, changed);
        Assert.False(await service.IsEligibleAsync(workflow, user.Id, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DecideAsync(workflow.SourceType,
            workflow.SourceId, new Actor(user), true, "Sin autoridad", default, workflow.PublicId));
        Assert.False(voter.ChangeTracker.HasChanges());
        Assert.Equal(first.Id, (await security.ApprovalWorkflowDecisions.SingleAsync()).SysUserId);
        Assert.Equal(2, (await security.ApprovalWorkflows.AsNoTracking().SingleAsync()).CurrentLevel);
        Assert.Equal("Original", (await security.Positions.AsNoTracking().SingleAsync()).Name);

        if (revoked == "group")
            await security.SysGroups.Where(x => x.Id == group.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, true));
        await using var final = fixture.CreateContext();
        await new AccessChangeTaskApplicationService(final, new Actor(substitute)).ApproveAsync(task.PublicId, new("Suplente"));
        Assert.Equal("Approved", (await final.ApprovalWorkflows.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(new[] { first.Id, substitute.Id }, await final.ApprovalWorkflowDecisions.OrderBy(x => x.Level)
            .Select(x => x.SysUserId).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PolicyActivationChecksItsOwnLevelsWithoutCreatingAnApprovalRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        var service = new AccessChangeTaskApplicationService(db, new Actor(requester));
        var policy = await service.CreateActionGovernancePolicyAsync(new("BAJA", "Baja de Persona", nameof(Person),
            ExecutionOperationTypes.Delete, "Governed", 2,
            ApprovalLevels: [new() { UserId = approver.PublicId }, new() { UserId = approver.PublicId }]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ActivateActionGovernancePolicyAsync(policy.Id));
        db.ChangeTracker.Clear();
        Assert.Equal("Inactive", (await db.ActionGovernancePolicies.SingleAsync(x => x.PublicId == policy.Id)).Status);

        var accessPolicy = new AccessGovernancePolicy { Code = "NIVELES", Name = "Niveles de acceso", Status = "Inactive",
            AppliesToGrant = true, RequiredApprovalCount = 2,
            ApprovalLevels = [new() { UserId = approver.PublicId }, new() { UserId = approver.PublicId }] };
        db.Add(accessPolicy); await db.SaveChangesAsync();
        var access = new AccessGovernancePolicyService(db, audit: PartialUpdateSqlFixture.Audit(db));
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.ActivateByInternalIdAsync(accessPolicy.Id, true));
        var request = PutAccessGovernancePolicyRequest.From(await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(accessPolicy));
        request.Status = "Active";
        request.ConfirmGlobalScope = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.UpdateAsync(accessPolicy.PublicId, request));
        db.ChangeTracker.Clear();
        Assert.Equal("Inactive", (await db.AccessGovernancePolicies.SingleAsync()).Status);

        // La administración queda directa; un único aprobador explícito es válido antes de conocer al futuro solicitante.
        var stored = await db.ActionGovernancePolicies.SingleAsync(x => x.PublicId == policy.Id);
        stored.ApprovalLevels = [new() { UserId = approver.PublicId }]; stored.RequiredApprovalCount = 1;
        accessPolicy = await db.AccessGovernancePolicies.SingleAsync();
        accessPolicy.ApprovalLevels = [new() { UserId = approver.PublicId }]; accessPolicy.RequiredApprovalCount = 1;
        await db.SaveChangesAsync();
        Assert.Equal("Active", (await service.ActivateActionGovernancePolicyAsync(policy.Id)).Status);
        request = PutAccessGovernancePolicyRequest.From(await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(accessPolicy));
        request.Status = "Active";
        request.ConfirmGlobalScope = true;
        Assert.Equal(UseCaseHttpStatus.Ok, (await access.UpdateAsync(accessPolicy.PublicId, request)).Status);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal("Active", (await db.AccessGovernancePolicies.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RepeatedAndOverlappingApproversCannotCreateAnImpossibleModelRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var other = await AddApproverAsync(db, "otra");
        var group = new SysGroup { Code = "SOLO", Name = "Un aprobador", IsActive = true };
        var pair = new SysGroup { Code = "DOS", Name = "Dos aprobadores", IsActive = true };
        db.AddRange(group, pair); await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(new SysUserGroup { SysGroupId = group.Id, SysUserId = approver.Id },
            new SysUserGroup { SysGroupId = pair.Id, SysUserId = approver.Id },
            new SysUserGroup { SysGroupId = pair.Id, SysUserId = other.Id });
        await db.SaveChangesAsync();
        var originalVersion = position.RowVersion.ToArray();
        foreach (var levels in new List<ApprovalLevelDefinition>[]
        {
            [new() { UserId = approver.PublicId }, new() { UserId = approver.PublicId }],
            [new() { GroupId = group.PublicId }, new() { GroupId = group.PublicId }],
            [new() { GroupId = group.PublicId }, new() { UserId = approver.PublicId }, new() { GroupId = pair.PublicId }]
        })
        {
            await SetAttributeLevelsAsync(db, levels);
            await AssertRequestHasNoCapacityAsync(db, requester, position.PublicId, originalVersion);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NamedLevelsRequireActivePermittedUsersAndHonorRequesterSelfApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var originalVersion = position.RowVersion.ToArray();
        await SetAttributeLevelsAsync(db, [new() { UserId = requester.PublicId }]);
        await AssertRequestHasNoCapacityAsync(db, requester, position.PublicId, originalVersion);

        await SetAttributeLevelsAsync(db, [new() { UserId = approver.PublicId }]);
        (await db.SysUsers.SingleAsync(x => x.Id == approver.Id)).IsActive = false;
        await db.SaveChangesAsync();
        await AssertRequestHasNoCapacityAsync(db, requester, position.PublicId, originalVersion);
        (await db.SysUsers.SingleAsync(x => x.Id == approver.Id)).IsActive = true;
        var roleLink = await db.SysUserRoles.SingleAsync(x => x.SysUserId == approver.Id);
        roleLink.IsDeleted = true; await db.SaveChangesAsync();
        await AssertRequestHasNoCapacityAsync(db, requester, position.PublicId, originalVersion);

        await SetAttributeLevelsAsync(db, [new() { UserId = requester.PublicId }], allowSelfApproval: true);
        var task = await RequestAttributesAsync(db, requester, position.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await new AccessChangeTaskApplicationService(db, new Actor(requester)).ApproveAsync(task.PublicId, new("Aprobado"))).Status);
        db.ChangeTracker.Clear();
        Assert.Equal("Approved", (await db.ApprovalWorkflows.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GroupApprovalPreservesTheOnlyCandidateForTheNextLevel()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var other = await AddApproverAsync(db, "otra");
        var group = new SysGroup { Code = "APROBADORES", Name = "Aprobadores", IsActive = true };
        db.Add(group); await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(new SysUserGroup { SysGroupId = group.Id, SysUserId = approver.Id },
            new SysUserGroup { SysGroupId = group.Id, SysUserId = other.Id });
        await db.SaveChangesAsync();
        await SetAttributeLevelsAsync(db, [new() { GroupId = group.PublicId }, new() { UserId = approver.PublicId }]);
        var task = await RequestAttributesAsync(db, requester, position.PublicId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, new("Primero")));
        Assert.Contains("niveles", error.Message);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.Equal(1, (await db.ApprovalWorkflows.SingleAsync()).CurrentLevel);
        Assert.Equal("Original", (await db.Positions.SingleAsync()).Name);
        await new AccessChangeTaskApplicationService(db, new Actor(other)).ApproveAsync(task.PublicId, new("Nivel uno"));
        await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, new("Nivel dos"));
        db.ChangeTracker.Clear();
        Assert.Equal("Approved", (await db.ApprovalWorkflows.SingleAsync()).Status);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccessRequestsUseTheSameLevelCapacityAndCurrentMembershipChecks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        var other = await AddApproverAsync(db, "otra");
        var group = new SysGroup { Code = "ACCESOS", Name = "Aprobadores de acceso", IsActive = true };
        db.Add(group); await db.SaveChangesAsync();
        db.SysUserGroups.Add(new SysUserGroup { SysGroupId = group.Id, SysUserId = approver.Id });
        await db.SaveChangesAsync();
        var policy = new AccessGovernancePolicy { Code = "ACCESO", Name = "Accesos", Status = "Active",
            RequiredApprovalCount = 2, ApprovalLevels = [new() { GroupId = group.PublicId }, new() { GroupId = group.PublicId }] };
        db.Add(policy); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { Status = "PendingApproval", TaskNumber = "CAPACIDAD", RequiredApprovalCount = 2, Justification = "Revisión de acceso",
            GovernancePolicyIds = policy.PublicId.ToString(), CreatedBySysUserId = requester.Id };
        db.Add(task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        db.SysUserGroups.Add(new SysUserGroup { SysGroupId = group.Id, SysUserId = other.Id });
        await db.SaveChangesAsync();
        // Recrear el comando después del rollback: no reutilizar claves temporales de la entidad fallida.
        task = new AccessRemediationTask { Status = "PendingApproval", TaskNumber = "CAPACIDAD", RequiredApprovalCount = 2, Justification = "Revisión de acceso",
            GovernancePolicyIds = policy.PublicId.ToString(), CreatedBySysUserId = requester.Id };
        db.Add(task); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        var membership = await db.SysUserGroups.SingleAsync(x => x.SysGroupId == group.Id && x.SysUserId == other.Id);
        membership.IsDeleted = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ApprovalWorkflowService(db).DecideAsync("Access", task.PublicId, new Actor(approver), true, "Aprobar", default));
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        // La falta de capacidad futura no impide rechazar la solicitud.
        await new ApprovalWorkflowService(db).DecideAsync("Access", task.PublicId, new Actor(approver), false, "Sin segundo aprobador", default);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal("Rejected", (await db.ApprovalWorkflows.SingleAsync(x => x.Id == workflow.Id)).Status);
    }

    private static async Task<SysUser> AddApproverAsync(SataxisDbContext db, string username)
    {
        var user = new SysUser { Username = username, Email = username + "@example.invalid", DisplayName = username, IsActive = true };
        db.Add(user); await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = (await db.SysRoles.SingleAsync()).Id });
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task SetAttributeLevelsAsync(SataxisDbContext db, List<ApprovalLevelDefinition> levels, bool allowSelfApproval = false)
    {
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        policy.ApprovalLevels = levels;
        policy.RequiredApprovalCount = levels.Count;
        var parameter = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval);
        if (parameter is null)
            db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.AllowRequesterSelfApproval, Value = allowSelfApproval ? "true" : "false" });
        else parameter.Value = allowSelfApproval ? "true" : "false";
        await db.SaveChangesAsync();
    }

    private static async Task<ExecutionQueueItem> RequestAttributesAsync(SataxisDbContext db, SysUser requester, Guid positionId)
    {
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(positionId))!;
        await model.SaveAsync(positionId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest() with { Name = "Propuesta", Reason = "Cambio solicitado" });
        return await db.ExecutionQueueItems.SingleAsync();
    }

    private static async Task AssertRequestHasNoCapacityAsync(SataxisDbContext db, SysUser requester, Guid positionId, byte[] originalVersion)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAttributesAsync(db, requester, positionId));
        Assert.Contains("aprobadores elegibles", error.Message);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        var position = await db.Positions.SingleAsync(x => x.PublicId == positionId);
        Assert.Equal("Original", position.Name);
        Assert.Equal(originalVersion, position.RowVersion);
    }
}
