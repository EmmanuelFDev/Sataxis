using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AgileConfigurationKeepsThreeIndependentDecisionsAndAppliesOrRejectsTheWholeSave(bool rejectLast)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var (requester, approver) = await DecisionActorsAsync(db);
        var chapter = seeds.Single(x => x.Kind == "Chapter"); var role = seeds.Single(x => x.Kind == "Role");
        var until = DateTimeOffset.UtcNow.AddYears(2);
        var config = new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id,
            AgileRoleId = role.Id, Status = "Activo", ValidTo = until };
        var oldRole = new TechnicalRole { Code = "ANTERIOR", Name = "Composición anterior" };
        var newRole = new TechnicalRole { Code = "NUEVO", Name = "Composición propuesta" };
        db.AddRange(config, oldRole, newRole);
        foreach (var operation in new[] { "UpdateAttributes", "ChangeTechnicalComposition", "Deactivate" })
        {
            var authority = ModelBusinessActionScopes.Resolve(new(nameof(AgileStructureRoleConfiguration), operation));
            var policy = DecisionPolicy(authority.EntityType, authority.OperationType, approver);
            policy.Code += "_" + operation; db.Add(policy);
        }
        await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = config.Id, TechnicalRoleId = oldRole.Id });
        await db.SaveChangesAsync();
        await DecisionService(db, requester).UpdateStructureRoleConfigurationAsync(config.PublicId,
            new SaveAgileStructureRoleConfigurationRequest("Chapter", chapter.PublicId, role.PublicId, null,
                until.AddDays(-1), [newRole.PublicId], [], "Guardado conjunto con tres decisiones")
            { RowVersion = Convert.ToBase64String(config.RowVersion), Status = "Inactivo" });
        db.ChangeTracker.Clear(); var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, flows.Length);
        var notices = await db.UserNotifications.Include(x => x.Occurrence).Where(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending").ToArrayAsync();
        Assert.Equal(3, notices.Length);
        foreach (var flow in flows) Assert.Single(notices, x => x.Occurrence.ApprovalWorkflowId == flow.PublicId);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); var pending = await DecisionConfigurationStateAsync(fixture, config.Id);
        async Task Apply() => await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
            .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(config.Id, snapshot.AfterJson, task.Id);
        var decisions = new AccessChangeTaskApplicationService(db, new DecisionActor(approver));
        for (var i = 0; i < flows.Length; i++)
        {
            task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
            var result = rejectLast && i == 2
                ? await decisions.RejectAsync(task.PublicId, new("Rechazo del último flujo", flows[i].PublicId))
                : await decisions.ApproveAsync(task.PublicId, new("Aprobación independiente", flows[i].PublicId));
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status); db.ChangeTracker.Clear();
            task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            if (i < 2 || rejectLast)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(Apply);
                Assert.Equal(pending, await DecisionConfigurationStateAsync(fixture, config.Id));
            }
            else await Apply();
        }
        await using var verify = fixture.CreateContext();
        var finalFlows = await verify.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, finalFlows.Take(2).Count(x => x.Status == "Approved"));
        Assert.Equal(rejectLast ? "Rejected" : "Approved", finalFlows[2].Status);
        Assert.Equal(!rejectLast, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        if (rejectLast) Assert.Equal(pending, await DecisionConfigurationStateAsync(fixture, config.Id));
        else
        {
            var applied = await verify.AgileStructureRoleConfigurations.SingleAsync();
            Assert.Equal("Inactivo", applied.Status); Assert.Equal(until.AddDays(-1), applied.ValidTo);
            Assert.Equal(newRole.Id, (await verify.AgileStructureRoleTechnicalRoles.SingleAsync()).TechnicalRoleId);
            var state = await DecisionConfigurationStateAsync(fixture, config.Id); await Apply();
            Assert.Equal(state, await DecisionConfigurationStateAsync(fixture, config.Id));
        }
        Assert.Equal(rejectLast ? 0 : 1, await verify.AuditLogs.CountAsync(x => x.Action == "ApplyAgileStructureRoleConfigurationChange"));
    }
}
