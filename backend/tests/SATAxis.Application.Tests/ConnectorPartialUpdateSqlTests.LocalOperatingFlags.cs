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
    [InlineData(false)]
    [InlineData(true)]
    public async Task OperatingFlagsApplyLocallyAndGuardAnExecutionStartedAfterSubmission(bool startsAfterSubmission)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), startsAfterSubmission ? 1 : 0);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var connector = await db.Connectors.Include(row => row.TechnicalConnection).SingleAsync();
        connector.OperationalConfigurationJson = """{"mode":"Production","claveInterna":"conservar"}""";
        await db.SaveChangesAsync();
        var tasks = new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit);
        var service = new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), audit, modelTasks: tasks);
        var result = await service.PatchAsync(seed.Connector, JsonSerializer.SerializeToElement(new
        {
            rowVersion = connector.RowVersion, changes = new { readOnlyMode = false, supportsRemediation = true, configuration = new { mode = "QA" } },
            operationReason = "Cambiar el comportamiento de un conector de prueba"
        }));
        Assert.True(result.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(result.Value));
        var proposal = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        if (startsAfterSubmission)
        {
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, proposal.Status);
            var flow = await db.ApprovalWorkflows.SingleAsync(row => row.SourceId == proposal.PublicId);
            db.Add(new ConnectorRun { ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId, TechnicalConnectionType = "SqlServer",
                RunNumber = "QA-FLAGS-P200", Status = ConnectorRunStatuses.Running });
            await db.SaveChangesAsync();
            var voted = await new AccessChangeTaskApplicationService(db, approver, audit: audit)
                .ApproveAsync(proposal.PublicId, new("Aprobado", flow.PublicId));
            Assert.Equal(ModelChangeRequestStatuses.Failed, Assert.IsType<AccessChangeTaskDto>(voted.Value).ApplicationStatus);
            Assert.Equal("VersionConflict", (await db.ModelChangeAttempts.SingleAsync()).FailureCode);
        }
        else Assert.Equal(ModelChangeRequestStatuses.Applied, proposal.Status);

        var effective = await db.Connectors.AsNoTracking().SingleAsync();
        var config = JsonNode.Parse(effective.OperationalConfigurationJson)!;
        Assert.Equal(startsAfterSubmission, effective.ReadOnlyMode);
        Assert.Equal(!startsAfterSubmission, effective.SupportsRemediation);
        Assert.Equal(startsAfterSubmission ? "Production" : "QA", config["mode"]!.GetValue<string>());
        Assert.Equal("conservar", config["claveInterna"]!.GetValue<string>());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.JobType != ExecutionQueueTypes.Notification));
    }
}
