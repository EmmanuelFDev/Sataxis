using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task SoDEvent194NotifiesTheWholeAppliedCommandAndKeepsNoOpsSilent(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var (requester, approver, first, second) = await SeedAsync(setup);
        if (!governed)
        {
            setup.ActionGovernancePolicies.RemoveRange(await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(SoDRule)).ToArrayAsync());
            await setup.SaveChangesAsync();
            await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(SoDRule));
        }
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var service = Rules(db, requester);
        SoDRuleLifecycleService Mutation() => governed ? service
            : new(db, new AccessChangeTaskApplicationService(db, new Actor(requester) { ModelSubmissionKey = Guid.NewGuid() },
                audit: PartialUpdateSqlFixture.Audit(db)), PartialUpdateSqlFixture.Audit(db));
        var created = await Mutation().SaveDefinitionAsync(null, RuleRequest(first, second));
        var response = created.Value!;
        if (governed)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var task = await TaskAsync(db, response.GovernedTask!);
            await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task); await CompleteAsync(db, task);
        }
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == response.Id).ToArrayAsync());
        Assert.DoesNotContain("Registrar regla de prueba", fact.Summary);
        var copy = Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync());
        Assert.Equal(requester.Id, copy.RecipientSysUserId);
        var current = (await service.GetDefinitionAsync(response.Id))!;
        await Mutation().SaveDefinitionAsync(current.Id, PutSoDRuleRequest.From(current).ToSaveRequest(), PutSoDRuleRequest.From(current));
        Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == response.Id).ToArrayAsync());
        async Task Finish()
        {
            if (!governed) return;
            var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(SoDRule) && x.Status != ExecutionQueueStatuses.Completed);
            await ApproveAllAsync(db, approver, root);
            if (root.OperationType == ExecutionOperationTypes.Delete)
            {
                root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                Assert.True((int)(await service.ApplyDeleteByInternalIdAsync(root.EntityId!.Value, root.Id)).Status < 400);
            }
            else await ApplyAsync(db, requester, root);
            await CompleteAsync(db, root);
        }
        async Task Save(string name, string status, int expected)
        {
            var value = (await service.GetDefinitionAsync(response.Id))!;
            var put = PutSoDRuleRequest.From(value);
            Assert.Equal(OperationStatus.Success,
                (await Mutation().SaveDefinitionAsync(value.Id, put.ToSaveRequest() with { Name = name, Status = status,
                    OperationReason = "Actualizar regla de prueba" }, put)).Status);
            await Finish();
            Assert.Equal(expected, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == response.Id));
        }
        await Save("Regla actualizada", current.Status, 2);
        await Save("Regla actualizada", current.Status == "Active" ? "Inactive" : "Active", 3);
        await Save("Regla actualizada", current.Status, 4);
        Assert.True((int)(await Mutation().DeleteAsync(response.Id, operationReason: "Eliminar regla de prueba")).Status < 400);
        await Finish();
        await using var verify = fixture.CreateContext();
        Assert.Equal(5, await verify.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == response.Id));
        Assert.True(await verify.SoDRules.IgnoreQueryFilters().AnyAsync(x => x.PublicId == response.Id && x.IsDeleted));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccessPolicyEvent194PreservesItsGovernedReservationAndOneAppliedResult(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var (requester, approver, role, _) = await SeedAsync(setup);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(AccessGovernancePolicy));
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(AccessGovernancePolicy)).ToArrayAsync())
            { policy.ExecutionMode = "Governed"; policy.RequiredApprovalCount = 1; policy.ApprovalLevels = [new() { UserId = approver.PublicId }]; }
        }
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var service = PolicyModels(db, requester);
        var result = await service.CreateAccessAsync(new("AVISO-194", "Política de aviso", 1, false, true, true, "", null, null, "", "", role.PublicId,
            null, "Inactive", ApprovalLevels: [new() { UserId = approver.PublicId }]) { OperationReason = "Motivo privado de alta" });
        Assert.True((int)result.Status < 400);
        var policyId = await db.AccessGovernancePolicies.Where(x => x.Code == "AVISO-194").Select(x => x.PublicId).SingleAsync();
        if (governed)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessGovernancePolicy));
            await ApproveAllAsync(db, approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await service.ApplyByInternalTaskIdAsync(task.Id); await service.ApplyByInternalTaskIdAsync(task.Id); await CompleteAsync(db, task);
        }
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == policyId).ToArrayAsync());
        Assert.DoesNotContain("Motivo privado", fact.Summary);
        Assert.Equal(requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.SourceType == "Model" && x.Kind == "ProcessResult");
        async Task Finish()
        {
            if (!governed) return;
            var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessGovernancePolicy) && x.Status != ExecutionQueueStatuses.Completed);
            await ApproveAllAsync(db, approver, root); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await service.ApplyByInternalTaskIdAsync(root.Id); await service.ApplyByInternalTaskIdAsync(root.Id); await CompleteAsync(db, root);
        }
        async Task Save(string name, string status)
        {
            var policy = await db.AccessGovernancePolicies.SingleAsync(x => x.PublicId == policyId); await db.Entry(policy).ReloadAsync();
            var put = new PutAccessGovernancePolicyRequest { RowVersion = policy.RowVersion.ToArray(), Code = policy.Code, Name = name,
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }], AppliesToGrant = true,
                AppliesToRevoke = true, TechnicalRoleId = role.PublicId, Status = status, OperationReason = "Actualizar política de prueba" };
            Assert.True((int)(await service.UpdateAccessAsync(policyId, put)).Status < 400);
        }
        await Save("Política actualizada", "Inactive"); await Finish();
        Assert.Equal(2, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == policyId));
        await Save("Política actualizada", "Inactive");
        Assert.Equal(2, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == policyId));
        await Save("Política actualizada", "Active"); await Finish();
        await Save("Política actualizada", "Inactive"); await Finish();
        Assert.True((int)(await service.DeleteAsync(nameof(AccessGovernancePolicy), policyId, "Eliminar política de prueba")).Status < 400); await Finish();
        await using var verify = fixture.CreateContext();
        Assert.Equal(5, await verify.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == policyId));
        var appliedFacts = await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == policyId).OrderBy(x => x.Id).ToArrayAsync();
        var appliedContext = !governed ? SATAxis.Infrastructure.Operations.NotificationCatalogContext.Read(appliedFacts[1].ContextJson)!
            : await SATAxis.Infrastructure.Operations.NotificationContextQuery.ForExecutionAsync(verify,
                await verify.ExecutionQueueItems.SingleAsync(task => task.PublicId == appliedFacts[1].ExecutionId), appliedFacts[1].Reference,
                default, includeTaskActors: true);
        var appliedName = Assert.Single(appliedContext.Changes, change => change.Field == "Nombre");
        Assert.Equal("Política de aviso", appliedName.Before); Assert.Equal("Política actualizada", appliedName.After);
        Assert.Equal(requester.Username, appliedContext.TaskActors!.Requester!.Username);
        if (!governed)
        {
            Assert.All(appliedFacts, value => Assert.NotNull(value.ContextJson));
            Assert.All(appliedFacts, value => Assert.DoesNotContain("Motivo privado", value.ContextJson!));
        }
        Assert.True(await verify.AccessGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.PublicId == policyId && x.IsDeleted));
    }
}
