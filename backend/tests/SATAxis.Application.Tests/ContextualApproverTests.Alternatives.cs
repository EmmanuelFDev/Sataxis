using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class ContextualApproverTests
{
    [Fact]
    public void PendingAnyLevelsCanChangeAlternativesWithoutChangingTheirStructure()
    {
        var before = new ApprovalLevelDefinition { LevelId = Guid.NewGuid(), UserId = Guid.NewGuid(), DecisionMode = ApprovalDecisionModes.Any };
        var after = before with { UserId = null, Approvers = [new() { UserId = before.UserId }, new() { GroupId = Guid.NewGuid() }] };
        Assert.True(ApprovalContinuityPersistence.SameStructure([before], [after]));
        Assert.True(ApprovalContinuityPersistence.SameStructure([after], [before]));
        Assert.False(ApprovalContinuityPersistence.SameStructure([before], [after with { Approvers = [] }]));
        Assert.False(ApprovalContinuityPersistence.SameStructure([before], [after with { LevelId = Guid.NewGuid() }]));
        Assert.False(ApprovalContinuityPersistence.SameStructure([before], [after with { DecisionMode = ApprovalDecisionModes.All }]));
        Assert.False(ApprovalContinuityPersistence.SameStructure([before], [before, after]));
        Assert.False(ApprovalContinuityPersistence.SameStructure([before with { DecisionMode = ApprovalDecisionModes.All }],
            [after with { DecisionMode = ApprovalDecisionModes.All }]));
        var other = before with { LevelId = Guid.NewGuid(), UserId = Guid.NewGuid() };
        Assert.False(ApprovalContinuityPersistence.SameStructure([before, other], [other, before]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAddedAlternativeNeverInheritsALegacyObligationOrItsVote(bool approved)
    {
        var before = new ApprovalLevelDefinition { GroupId = Guid.NewGuid(), DecisionMode = ApprovalDecisionModes.Any };
        var after = before with { GroupId = null, Approvers = [new() { UserId = Guid.NewGuid() }, new() { GroupId = before.GroupId }] };
        var original = new ApprovalObligation(Guid.NewGuid(), 1, null, before.GroupId, null, "Grupo original", []);
        var added = new ApprovalObligation(Guid.NewGuid(), 1, after.Approvers[0].UserId, null, null, "Alternativa", []) { Designation = 0 };
        var current = ApprovalContinuityPersistence.PreserveIds(new(false, [original]) { AnyLevels = [1] },
            new(false, [added, original with { Id = Guid.NewGuid(), Designation = 1 }]) { AnyLevels = [1] }, [before], [after],
            approved ? [new() { ObligationId = original.Id, Decision = "Approved" }] : []);
        Assert.Equal(added.Id, current.Obligations.Single(x => x.UserId == added.UserId).Id);
        Assert.Equal(original.Id, current.Obligations.Single(x => x.GroupId == before.GroupId).Id);
        Assert.Equal(2, current.Obligations.Select(x => x.Id).Distinct().Count());
        Assert.Equal(1, current.RequiredDecisions);
        Assert.Equal(approved ? 0 : 2, current.Remaining(approved ? new HashSet<Guid> { original.Id } : []).Count());
    }

    [Theory]
    [InlineData("Model", 1, false, true)]
    [InlineData("Model", 2, false, true)]
    [InlineData("Model", 1, true, true)]
    [InlineData("Model", 1, false, false)]
    [InlineData("Access", 1, false, true)]
    [InlineData("Access", 2, false, true)]
    [InlineData("Access", 1, true, true)]
    [InlineData("Access", 1, false, false)]
    public async Task AddingMixedAlternativesKeepsPendingVotesCountsAndOneNoticePerRecipient(string source, int editedLevel, bool voteFirst, bool approveLast)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var first = new SysUser { Username = "primero", Email = "primero@example.invalid", IsActive = true };
        var second = new SysUser { Username = "segundo", Email = "segundo@example.invalid", IsActive = true };
        var alternative = new SysUser { Username = "alternativa", Email = "alternativa@example.invalid", IsActive = true };
        var person = new Person { EmployeeNumber = "ALT", FirstName = "Ana", LastName = "Vera", Email = "ana@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var originalGroup = new SysGroup { Code = "ORIGINAL", Name = "Grupo original", IsActive = true };
        var addedGroup = new SysGroup { Code = "ALTERNATIVAS", Name = "Grupo alternativo", IsActive = true };
        db.AddRange(first, second, alternative, person, role, originalGroup, addedGroup);
        await db.SaveChangesAsync();
        var responsible = new SysUser { Username = "responsable", Email = person.Email, PersonId = person.Id, IsActive = true };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación", FunctionalOwnerPersonId = person.Id };
        db.AddRange(responsible, application);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new[] { first, second, alternative, responsible }.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
        db.SysUserGroups.AddRange(new SysUserGroup { SysUserId = first.Id, SysGroupId = originalGroup.Id },
            new SysUserGroup { SysUserId = alternative.Id, SysGroupId = addedGroup.Id },
            new SysUserGroup { SysUserId = responsible.Id, SysGroupId = addedGroup.Id });
        var levels = new List<ApprovalLevelDefinition>
        {
            new() { LevelId = Guid.NewGuid(), GroupId = originalGroup.PublicId, Label = originalGroup.Name, DecisionMode = ApprovalDecisionModes.Any },
            new() { LevelId = Guid.NewGuid(), UserId = second.PublicId, Label = second.Username, DecisionMode = ApprovalDecisionModes.Any }
        };
        var circuit = new ApprovalPolicyFlowDefinition(Guid.NewGuid(), "Circuito", [source == "Model" ? "UpdateAttributes" : "Grant"], levels);
        var modelPolicy = new ActionGovernancePolicy { Code = "MODELO", Name = "Cambios", EntityType = nameof(BusinessApplication),
            OperationType = "UpdateAttributes", ExecutionMode = "Governed", Status = "Active", Flows = [circuit] };
        var accessPolicy = new AccessGovernancePolicy { Code = "ACCESO", Name = "Accesos", Status = "Active", AppliesToGrant = true, AppliesToRevoke = false, Flows = [circuit] };
        if (source == "Model") db.Add(modelPolicy); else db.Add(accessPolicy);
        await db.SaveChangesAsync();
        AccessRemediationTask? accessTask = null;
        ExecutionQueueItem? modelTask = null;
        if (source == "Model")
        {
            var requirement = new ModelChangeApprovalRequirement("UpdateAttributes", modelPolicy.PublicId, modelPolicy.Name, null,
                "Governed", 2, false, levels, nameof(BusinessApplication));
            modelTask = new() { EntityType = nameof(BusinessApplication), EntityId = application.Id, Status = ExecutionQueueStatuses.Paused,
                OperationType = "UpdateAttributes", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                PayloadJson = JsonSerializer.Serialize(new { requiredApprovalCount = 2, operationTypes = new[] { "UpdateAttributes" },
                    policyScopes = new[] { new ModelChangePolicyScope(nameof(BusinessApplication), "UpdateAttributes") },
                    approvalRequirements = new[] { requirement } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
            db.Add(modelTask);
        }
        else
        {
            accessTask = new() { TaskNumber = "ALTERNATIVAS", Status = AccessRemediationStatuses.PendingApproval,
                RequiredApprovalCount = 2, RequiresJustification = true, Justification = "Revisión de alternativas", RemediationType = "Grant",
                GovernancePolicyIds = accessPolicy.PublicId.ToString(), BusinessApplicationId = application.Id };
            db.Add(accessTask);
        }
        await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        var cycle = flow.ReportCycleId;
        var service = new ApprovalWorkflowService(db);
        async Task Decide(SysUser actor, bool approve = true)
        {
            var state = await service.DecisionStateAsync(flow, actor.Id, default);
            Assert.True(state.CanDecide, state.BlockReason);
            await service.DecideAsync(source, flow.SourceId, new Approver(actor), approve, "Voto conservado", default,
                flow.PublicId, flow.CurrentLevel, flow.Resolution is null ? null : Assert.Single(state.ObligationIds),
                flow.ReportCycleId, Convert.ToBase64String(flow.RowVersion));
            await db.SaveChangesAsync();
        }
        if (voteFirst) await Decide(first);
        var earlierVotes = await db.ApprovalWorkflowDecisions.AsNoTracking().ToArrayAsync();
        var originalNoticeCount = await db.NotificationOccurrences.CountAsync(x => x.Kind == "ApprovalPending");
        var edited = levels[editedLevel - 1];
        var updated = levels.ToList();
        updated[editedLevel - 1] = edited with { UserId = null, GroupId = null, Approvers =
        [
            new() { GroupId = addedGroup.PublicId, Label = addedGroup.Name },
            .. edited.ReadApprovers(),
            new() { SourceId = source == "Model" ? "Application.Functional" : "Targets.ApplicationFunctional" }
        ] };
        var proposed = new List<ApprovalPolicyFlowDefinition> { circuit with { Levels = updated } };
        await ApprovalContinuityPersistence.RequirePolicyStructureAsync(db, source == "Model" ? modelPolicy.PublicId : accessPolicy.PublicId,
            source == "Access", true, [circuit], proposed, default);
        if (source == "Model") modelPolicy.Flows = proposed; else accessPolicy.Flows = proposed;
        await db.SaveChangesAsync();

        Assert.Equal("Pending", flow.Status);
        Assert.Equal(voteFirst ? 2 : 1, flow.CurrentLevel);
        Assert.Equal(cycle, flow.ReportCycleId);
        var resolution = Assert.IsType<ApprovalResolution>(flow.Resolution);
        Assert.Equal(2, resolution.RequiredDecisions);
        if (editedLevel == flow.CurrentLevel)
        {
            var addedState = await service.DecisionStateAsync(flow, alternative.Id, default);
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.DecideAsync(source, flow.SourceId,
                new Approver(alternative), true, "Versión anterior", default, flow.PublicId, flow.CurrentLevel,
                Assert.Single(addedState.ObligationIds), flow.ReportCycleId, Convert.ToBase64String([1, 2, 3])));
        }
        Assert.Equal(earlierVotes.Select(x => (x.Id, x.SysUserId, x.Decision, x.Comment)),
            (await db.ApprovalWorkflowDecisions.AsNoTracking().ToArrayAsync()).Select(x => (x.Id, x.SysUserId, x.Decision, x.Comment)));
        Assert.Equal(originalNoticeCount, await db.NotificationOccurrences.CountAsync(x => x.Kind == "ApprovalPending"));
        var addedReceipts = await db.UserNotifications.Where(x => x.RecipientSysUserId == alternative.Id || x.RecipientSysUserId == responsible.Id).ToArrayAsync();
        Assert.Equal(editedLevel == flow.CurrentLevel ? 2 : 0, addedReceipts.Length);
        Assert.Equal(addedReceipts.Length, addedReceipts.Select(x => (x.NotificationOccurrenceId, x.RecipientSysUserId)).Distinct().Count());
        if (accessTask is not null) Assert.Equal(2, accessTask.RequiredApprovalCount);
        if (!voteFirst) await Decide(editedLevel == 1 ? alternative : first);
        await Decide(editedLevel == 2 ? alternative : second, approveLast);
        Assert.Equal(approveLast ? "Approved" : "Rejected", flow.Status);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
        if (modelTask is not null) Assert.Equal(approveLast, await ModelChangeApprovalGate.IsSatisfiedAsync(db, modelTask, default));
        if (accessTask is not null) Assert.Equal(approveLast, await AccessApprovalPolicyValidity.HasContextualAuthorizationAsync(db, accessTask, flow, default));

        var frozen = flow.ResolutionJson;
        if (source == "Model") modelPolicy.Flows = [circuit]; else accessPolicy.Flows = [circuit];
        await db.SaveChangesAsync();
        Assert.Equal(frozen, flow.ResolutionJson);
        Assert.Equal(approveLast ? "Approved" : "Rejected", flow.Status);
    }
}
