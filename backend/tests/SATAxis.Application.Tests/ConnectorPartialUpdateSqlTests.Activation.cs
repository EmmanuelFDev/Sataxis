using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, false), InlineData(true, true), InlineData(false, false), InlineData(false, true)]
    public async Task ExistingTechnicalDefinitionActivationRequiresItsOwnDecision(bool connector, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 1);
        await using var db = fixture.CreateContext();
        if (connector) (await db.Connectors.SingleAsync()).Status = "Inactive";
        else (await db.TechnicalConnections.SingleAsync()).Status = "Inactive";
        await db.SaveChangesAsync();
        var id = connector ? seed.Connector : seed.Connection;
        var version = connector ? (await db.Connectors.SingleAsync()).RowVersion : (await db.TechnicalConnections.SingleAsync()).RowVersion;
        var patch = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(version),
            operationReason = "Activar la definición técnica", changes = new { status = "Active" } }, Json);
        var saved = connector ? await GovernedConnectors(db).PatchAsync(id, patch) : await GovernedConnections(db).PatchAsync(id, patch);
        Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
        var taskId = JsonSerializer.SerializeToNode(saved.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>();
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == taskId && x.IsCurrent);
        var approverId = await db.SysUsers.Where(x => x.PublicId == approver.SysUserPublicId).Select(x => x.Id).SingleAsync();
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approverId, taskId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyTechnicalModelAsync(db, connector, task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(taskId)
            : await decisions.RejectAsync(taskId, new("No activar"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await ApplyTechnicalModelAsync(db, connector, task.Id);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyTechnicalModelAsync(db, connector, task.Id));
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve ? "Active" : "Inactive", connector ? (await verify.Connectors.SingleAsync()).Status
            : (await verify.TechnicalConnections.SingleAsync()).Status);
        Assert.Equal(connector ? "Conector" : "Conexión", connector ? (await verify.Connectors.SingleAsync()).Name
            : (await verify.TechnicalConnections.SingleAsync()).Name);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        if (approve) await ApplyTechnicalModelAsync(db, connector, task.Id);
    }
}
