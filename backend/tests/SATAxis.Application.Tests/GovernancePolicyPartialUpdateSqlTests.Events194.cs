using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class GovernancePolicyPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LegacyActionPolicyWritersPublishTheSameAppliedFactsWithoutExposingTheirDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var user = await SeedActionReaderAsync(fixture);
        await using var db = new SataxisDbContext(fixture.Options, new PolicyReader(user));
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var actions = new AccessChangeTaskApplicationService(db, new PolicyReader(user), audit: PartialUpdateSqlFixture.Audit(db));
        var definition = ModelActionExecutionPolicies.Defaults.First(item => item.EntityType != nameof(ActionGovernancePolicy));
        var created = await actions.CreateActionGovernancePolicyAsync(new("LEGACY194", "Política interna", definition.EntityType,
            definition.OperationType, ActionExecutionModes.Governed, 0, "Inactive") { OperationReason = "Motivo interno reservado" });
        await actions.ActivateActionGovernancePolicyAsync(created.Id);
        await actions.ActivateActionGovernancePolicyAsync(created.Id);
        var put = (await ReadPutAsync(fixture, created.Id, true)).Deserialize<PutActionGovernancePolicyRequest>(Json)!;
        put.Name = "Política interna renombrada"; put.Status = "Inactive";
        Assert.Equal(UseCaseHttpStatus.Ok, (await actions.UpdateActionGovernancePolicyAsync(created.Id, put)).Status);
        await actions.DeactivateActionGovernancePolicyAsync(created.Id);
        await actions.DeleteActionGovernancePolicyAsync(created.Id);
        var facts = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog" && notice.ResourceId == created.Id).ToArrayAsync();
        Assert.Equal(4, facts.Length);
        Assert.All(facts, fact => Assert.DoesNotContain("Motivo interno reservado", fact.Summary));
        var changeContexts = facts.Select(fact => NotificationCatalogContext.Read(fact.ContextJson)!).ToArray();
        var rename = Assert.Single(changeContexts.Where(context => context.Changes.Any(change =>
            change.Field == "Nombre" && change.Before == "Política interna" && change.After == "Política interna renombrada")));
        Assert.Equal(new[] { "Estado", "Nombre" }, rename.Changes.Select(change => change.Field).Order().ToArray());
        var copies = await db.UserNotifications.Include(copy => copy.Occurrence).Where(copy => copy.Occurrence.SourceType == "Catalog" && copy.Occurrence.ResourceId == created.Id).ToArrayAsync();
        Assert.Equal(4, copies.Length); Assert.All(copies, copy => Assert.Equal(user.Id, copy.RecipientSysUserId));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ActionPolicyFactsHaveDirectAndQueuedParityWithoutRepeatingTheWorkerResult(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var user = await SeedActionReaderAsync(fixture);
        var actor = new PolicyReader(user); await using var db = new SataxisDbContext(fixture.Options, actor);
        var approver = new SysUser { Username = "aprobador-politicas", Email = "aprobador-politicas@example.invalid", DisplayName = "Aprobador de políticas", IsActive = true };
        if (queued)
        {
            db.Add(approver);
            await db.SaveChangesAsync();
            db.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = await db.SysRoles.Select(x => x.Id).SingleAsync() });
            await db.SaveChangesAsync();
        }
        foreach (var operation in new[] { "Create", "UpdateAttributes", "Activate", "Deactivate", "Delete" })
            db.Add(new ActionGovernancePolicy { Code = "META194" + operation, Name = "Gobierno del catálogo de políticas",
                EntityType = nameof(ActionGovernancePolicy), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = queued ? 1 : 0,
                ApprovalLevels = queued ? [new() { UserId = approver.PublicId }] : [] });
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var access = Access(db);
        var models = new GovernancePolicyModelService(db, new AccessChangeTaskApplicationService(db, actor), access, access, PartialUpdateSqlFixture.Audit(db));
        var definition = ModelActionExecutionPolicies.Defaults.First(item => item.EntityType != nameof(ActionGovernancePolicy));
        Assert.Equal(UseCaseHttpStatus.Ok, (await models.CreateActionAsync(new("EVENT194", "Política de prueba", definition.EntityType,
            definition.OperationType, ActionExecutionModes.Governed, 0, "Inactive") { OperationReason = "Motivo privado de política" })).Status);
        var policy = await db.ActionGovernancePolicies.SingleAsync(row => row.Code == "EVENT194");
        async Task Finish()
        {
            if (!queued) return;
            var task = await db.ExecutionQueueItems.SingleAsync(item => item.Status != "Completed");
            var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).ToArrayAsync();
            Assert.NotEmpty(flows);
            var decisions = new AccessChangeTaskApplicationService(db, new PolicyReader(approver), audit: PartialUpdateSqlFixture.Audit(db));
            foreach (var flow in flows)
                Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
            task.Status = "Running"; task.LockedByWorkerName = "politica194"; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
            await db.SaveChangesAsync();
            await models.ApplyByInternalTaskIdAsync(task.Id); await models.ApplyByInternalTaskIdAsync(task.Id);
            var continuation = DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, TemporaryPrimaryMovementSqlTests.LateRecipientContinuation>();
            ((TemporaryPrimaryMovementSqlTests.LateRecipientContinuation)continuation).Reevaluate = () => Task.CompletedTask;
            await new ExecutionQueueService(db, recipientAccess: () => continuation)
                .CompleteOwnedByInternalIdAsync(task.Id, "politica194", new(true, "{}", ""));
            Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceId == task.PublicId
                && notice.Kind == "ProcessResult" && (notice.SourceType == "Model" || notice.SourceType == "Execution")));
            db.ChangeTracker.Clear();
        }
        if (queued) Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        await Finish();
        var body = await ReadPutAsync(fixture, policy.PublicId, true);
        body["operationReason"] = "Motivo privado de edición";
        var put = body.Deserialize<PutActionGovernancePolicyRequest>(Json)!;
        put.Name = "Política renombrada"; put.Status = "Active";
        Assert.Equal(UseCaseHttpStatus.Ok, (await models.UpdateActionAsync(policy.PublicId, put)).Status); await Finish();
        body = await ReadPutAsync(fixture, policy.PublicId, true);
        body["operationReason"] = "Motivo privado de estado";
        put = body.Deserialize<PutActionGovernancePolicyRequest>(Json)!;
        Assert.Equal(UseCaseHttpStatus.Ok, (await models.UpdateActionAsync(policy.PublicId, put)).Status); // Sin cambios.
        put.Status = "Inactive";
        Assert.Equal(UseCaseHttpStatus.Ok, (await models.UpdateActionAsync(policy.PublicId, put)).Status); await Finish();
        var deletion = await models.DeleteAsync(nameof(ActionGovernancePolicy), policy.PublicId, "Motivo privado de baja");
        Assert.Equal(queued ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.NoContent, deletion.Status); await Finish();
        var facts = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog" && notice.ResourceId == policy.PublicId).ToArrayAsync();
        Assert.Equal(4, facts.Length);
        Assert.All(facts, fact => Assert.DoesNotContain("Motivo privado", fact.Summary));
        var copies = await db.UserNotifications.Include(copy => copy.Occurrence).Where(copy => copy.Occurrence.ResourceId == policy.PublicId && copy.Occurrence.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(4, copies.Length); Assert.All(copies, copy => Assert.Equal(user.Id, copy.RecipientSysUserId));
        Assert.Equal(queued ? 4 : 0, await db.ExecutionQueueItems.CountAsync());
    }
}
