using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountModelWithoutApprovalKeepsOptionalReasonAbsent()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        var request = CompleteRequest(data, null);
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("reason").ValueKind);
        Assert.Equal("Absent", payload.RootElement.GetProperty("reasonContext").GetProperty("origin").GetString());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccountModelRequiresReasonForApprovalOrExplicitRequiredMode(bool approval)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: approval);
        if (!approval)
        {
            var policy = await db.ActionGovernancePolicies.SingleAsync(value => value.EntityType == nameof(Account)
                && value.OperationType == ExecutionOperationTypes.UpdateConnectors);
            policy.OperationReasonMode = nameof(ActionOperationReasonMode.Required);
            await db.SaveChangesAsync();
        }
        var request = CompleteRequest(data, null);
        Assert.Equal(UseCaseHttpStatus.BadRequest,
            (await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AuditLogs.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountAccessApprovalWaitsForHumanReasonWhenModelReasonWasOptionalAndAbsent()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        var role = await db.TechnicalRoles.SingleAsync();
        db.AccessGovernancePolicies.Add(new AccessGovernancePolicy
        {
            Code = "APROBACION-CUENTA", Name = "Aprobar acceso de Cuenta", Status = "Active",
            TechnicalRoleId = role.Id, AppliesToGrant = true, AppliesToRevoke = false,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = data.Approver.PublicId }]
        });
        await db.SaveChangesAsync();
        var model = Model(db, data.Requester);
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId, CompleteRequest(data, null))).Status);
        var parent = await db.ExecutionQueueItems.SingleAsync();
        parent.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyModelByInternalIdAsync(parent.Id);
        var access = await db.AccessRemediationTasks.SingleAsync(task => task.TechnicalRoleId == role.Id
            && task.RemediationType.EndsWith("Grant"));
        Assert.Equal(AccessRemediationStatuses.Created, access.Status);
        Assert.Equal(string.Empty, access.Justification);
        Assert.Equal(1, access.RequiredApprovalCount);
        Assert.Empty(await db.ApprovalWorkflows.Where(flow => flow.SourceId == access.PublicId).ToArrayAsync());
        using var context = JsonDocument.Parse(access.OperationReasonContextJson);
        Assert.Equal("Absent", context.RootElement.GetProperty("origin").GetString());
        Assert.Equal(parent.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        Assert.Equal(data.Requester.PublicId, context.RootElement.GetProperty("initiatorUserId").GetGuid());
        Assert.Equal(data.Requester.Id, await AccessRemediationRequesterResolver.ForTaskAsync(db, access, default));
    }
}
