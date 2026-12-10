using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IndependentConnectorOperationsRequireAndAuditTheHumanReasonWithoutChangingTheDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await using var db = fixture.CreateContext();
        var general = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == GovernanceParameterKeys.OperationReasonMode);
        if (general is null) db.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        else general.Value = "Required";
        var policy = await db.ActionGovernancePolicies.SingleOrDefaultAsync(x =>
            x.EntityType == nameof(Connector) && x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        if (policy is null)
            db.Add(new ActionGovernancePolicy { Code = "DIRECTA_OPERACIONES", Name = "Operaciones directas",
                EntityType = nameof(Connector), OperationType = ExecutionOperationTypes.UpdateAttributes,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        else
        {
            policy.ExecutionMode = ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = 0;
            policy.ApprovalLevels = [];
        }
        await db.SaveChangesAsync();

        var request = await OperationsPutAsync(db, seed.Connector);
        request["operations"]![0]!["timeoutSeconds"] = 137;
        var before = (await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).RowVersion.ToArray();
        var service = ContractOperations(db);
        var rejected = await service.ReplaceAsync(seed.Connector, request.Deserialize<PutConnectorOperationsRequest>(Json)!);
        Assert.Equal(UseCaseHttpStatus.BadRequest, rejected.Status);
        Assert.Contains("motivo", JsonSerializer.Serialize(rejected.Value), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, (await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).RowVersion);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());

        request["reason"] = " Corregir el tiempo de espera ";
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ReplaceAsync(seed.Connector,
            request.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
        var captured = await db.AuditLogs.SingleAsync(x => x.Action == "UpdateConnectorOperationConfiguration"
            && x.OperationReasonContextJson != null);
        Assert.Equal("Corregir el tiempo de espera", captured.Justification);
        Assert.DoesNotContain("reason", captured.NewValuesJson!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
