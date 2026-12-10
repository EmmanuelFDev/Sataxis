using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, "Active")]
    [InlineData(true, "Inactive")]
    [InlineData(false, "Active")]
    [InlineData(false, "Inactive")]
    public async Task TechnicalCreationRemainsUnusableUntilApprovedAndAppliesOnce(bool connector, string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 1);
        var payload = await TechnicalCreationPayloadAsync(fixture, seed, connector, status);
        Guid createdId, taskId;
        await using (var db = fixture.CreateContext())
        {
            var withoutReason = JsonNode.Parse(payload.GetRawText())!.AsObject();
            withoutReason.Remove("operationReason");
            var rejected = connector
                ? await GovernedConnectors(db).CreateAsync(JsonSerializer.SerializeToElement(withoutReason))
                : await GovernedConnections(db).CreateAsync(JsonSerializer.SerializeToElement(withoutReason));
            Assert.Equal(UseCaseHttpStatus.BadRequest, rejected.Status);
            Assert.False(await db.Connectors.IgnoreQueryFilters().AnyAsync(x => x.Code == "ALTA-GOBERNADA"));
            Assert.False(await db.TechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.Code == "ALTA-GOBERNADA"));
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            var result = connector ? await GovernedConnectors(db).CreateAsync(payload) : await GovernedConnections(db).CreateAsync(payload);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var response = JsonSerializer.SerializeToNode(result.Value, Json)!;
            createdId = response["id"]!.GetValue<Guid>(); taskId = response["governedTask"]!["id"]!.GetValue<Guid>();
            using var taskPayload = JsonDocument.Parse((await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId)).PayloadJson);
            Assert.Equal(connector ? "Incorporar un Conector para la prueba" : "Incorporar una Conexión Técnica para la prueba",
                taskPayload.RootElement.GetProperty("reason").GetString());
            Assert.DoesNotContain("operationReason", (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson,
                StringComparison.OrdinalIgnoreCase);
            Assert.True(response["creationPending"]!.GetValue<bool>());
            Assert.DoesNotContain(CreationSecret, response.ToJsonString());
        }
        await using (var db = fixture.CreateContext())
        {
            if (connector)
            {
                var draft = await db.Connectors.IgnoreQueryFilters().SingleAsync(x => x.PublicId == createdId);
                Assert.True(draft.CreationPending); Assert.Equal("Inactive", draft.Status);
                Assert.False(await db.Connectors.AnyAsync(x => x.PublicId == createdId));
                Assert.Empty(await db.ConnectorOperationConfigurations.Where(x => x.ConnectorId == draft.Id).ToArrayAsync());
                var test = await new ConnectorCaptureService(db, null!, new SecretProtector(), PartialUpdateSqlFixture.Audit(db), null!).TestAsync(createdId);
                Assert.False(test.Success);
            }
            else
            {
                var draft = await db.TechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.PublicId == createdId);
                Assert.True(draft.CreationPending); Assert.Equal("Inactive", draft.Status);
                Assert.False(await db.TechnicalConnections.AnyAsync(x => x.PublicId == createdId));
                Assert.Empty(await db.TechnicalConnectionParameters.Where(x => x.TechnicalConnectionId == draft.Id).ToArrayAsync());
                var dependent = JsonSerializer.SerializeToElement(new { code = "NO-USAR", name = "No usar", technicalConnectionId = createdId });
                Assert.Equal(UseCaseHttpStatus.BadRequest, (await GovernedConnectors(db).CreateAsync(dependent)).Status);
            }
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Equal("{}", snapshot.BeforeJson);
            Assert.DoesNotContain(CreationSecret, snapshot.AfterJson + snapshot.ApplicationCheckpointJson);
            var item = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            item.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyTechnicalModelAsync(db, connector, item.Id));
        }
        await using (var db = fixture.CreateContext())
        {
            await db.ExecutionQueueItems.Where(x => x.PublicId == taskId).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, ExecutionQueueStatuses.Paused));
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, approver).ApproveAsync(taskId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var item = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            item.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await ApplyTechnicalModelAsync(db, connector, item.Id);
            await ApplyTechnicalModelAsync(db, connector, item.Id);
        }
        await using var verify = fixture.CreateContext();
        if (connector)
        {
            var created = await verify.Connectors.SingleAsync(x => x.PublicId == createdId);
            Assert.False(created.CreationPending); Assert.Equal(status, created.Status);
            Assert.Equal(5, await verify.ConnectorOperationConfigurations.CountAsync(x => x.ConnectorId == created.Id));
            Assert.Contains(await verify.ConnectorOperationConfigurations.ToArrayAsync(), x => x.TimeoutSeconds == 121);
        }
        else
        {
            var created = await verify.TechnicalConnections.SingleAsync(x => x.PublicId == createdId);
            Assert.False(created.CreationPending); Assert.Equal(status, created.Status);
            var parameter = await verify.TechnicalConnectionParameters.SingleAsync(x => x.TechnicalConnectionId == created.Id && x.Key == "password");
            Assert.Equal(CreationSecret, new SecretProtector().Unprotect(parameter.Value));
            Assert.Null(JsonNode.Parse((await verify.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson!)!["protectedCredentials"]);
        }
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TechnicalCreationRegistrationRollsBackItsReservationWhenAuditFails(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 0);
        var payload = await TechnicalCreationPayloadAsync(fixture, seed, connector, "Active");
        await using (var db = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                if (connector) await new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), new FailingAudit(), modelTasks: ModelTasks(db)).CreateAsync(payload);
                else await new TechnicalConnectionConsoleApplicationService(db, new SecretProtector(), new FailingAudit(), modelTasks: ModelTasks(db)).CreateAsync(payload);
            });
        }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.Connectors.IgnoreQueryFilters().AnyAsync(x => x.Code == "ALTA-GOBERNADA"));
        Assert.False(await verify.TechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.Code == "ALTA-GOBERNADA"));
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Reject")]
    [InlineData("Revert")]
    [InlineData("Cancel")]
    public async Task DiscardedConnectionProposalErasesItsPrivateSecretAndPreservesItsEvidence(string action)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(TechnicalConnection), 1);
        var payload = await TechnicalCreationPayloadAsync(fixture, seed, false, "Active");
        Guid taskId, entityId; string evidence; byte[] capturedVersion;
        await using (var db = fixture.CreateContext())
        {
            var result = await GovernedConnections(db).CreateAsync(payload);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var response = JsonSerializer.SerializeToNode(result.Value, Json)!;
            entityId = response["id"]!.GetValue<Guid>(); taskId = response["governedTask"]!["id"]!.GetValue<Guid>();
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.NotNull(JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!["protectedCredentials"]);
            evidence = snapshot.AfterJson;
            capturedVersion = Convert.FromBase64String(JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!["rowVersion"]!.GetValue<string>());
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new AccessChangeTaskApplicationService(db, approver);
            if (action == "Reject") Assert.Equal(UseCaseHttpStatus.Ok, (await service.RejectAsync(taskId, new("Descartar alta de prueba"))).Status);
            else if (action == "Revert") Assert.Equal(UseCaseHttpStatus.Ok, (await service.RevertAsync(taskId)).Status);
            else Assert.Equal(ExecutionQueueStatuses.Cancelled, (await new ExecutionQueueService(db).CancelAsync(taskId, "Descartar alta de prueba"))!.Status);
        }
        await using (var verify = fixture.CreateContext())
        {
            var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Equal(evidence, snapshot.AfterJson);
            Assert.Null(snapshot.AppliedAt);
            var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!;
            Assert.Null(state["protectedCredentials"]); Assert.NotNull(state["payloadHash"]); Assert.NotNull(state["rowVersion"]);
            Assert.False(await verify.TechnicalConnections.AnyAsync(x => x.PublicId == entityId));
            Assert.Empty(await verify.TechnicalConnectionParameters.ToArrayAsync());
            var oldTask = await verify.ExecutionQueueItems.SingleAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => GovernedConnections(verify).ApplyModelChangeByInternalTaskIdAsync(oldTask.Id));
        }
        await using (var resubmit = fixture.CreateContext())
        {
            var definition = JsonSerializer.SerializeToNode(JsonSerializer.Deserialize<TechnicalConnectionDefinition>(evidence, Json)!
                .ToRequest(capturedVersion), Json)!;
            definition["credentials"] = new JsonObject { ["password"] = CreationSecret };
            definition["operationReason"] = "Volver a solicitar la Conexión Técnica";
            var result = await GovernedConnections(resubmit).UpdateAsync(entityId, definition.Deserialize<PutTechnicalConnectionRequest>(Json)!);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            Assert.Equal(2, await resubmit.ExecutionQueueItems.CountAsync());
            var fresh = await resubmit.AccessChangeEntitySnapshots.OrderByDescending(x => x.Id).FirstAsync();
            Assert.NotNull(JsonNode.Parse(fresh.ApplicationCheckpointJson!)!["protectedCredentials"]);
            Assert.Equal(ExecutionOperationTypes.Create, (await resubmit.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync()).OperationType);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionCredentialsHaveTheirOwnApprovalAndWaitForAttributesAndStatusTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(TechnicalConnection), 1);
        Guid taskId;
        await using (var db = fixture.CreateContext())
        {
            var put = await ConnectionPutAsync(fixture, seed.Connection);
            put["name"] = "Configuración, estado y credencial"; put["status"] = "Inactive";
            put["credentials"] = new JsonObject { ["password"] = CreationSecret };
            put["operationReason"] = "Corregir configuración, estado y credencial";
            var result = await GovernedConnections(db).UpdateAsync(seed.Connection, put.Deserialize<PutTechnicalConnectionRequest>(Json)!);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            taskId = JsonSerializer.SerializeToNode(result.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>();
        }
        await using (var db = fixture.CreateContext())
        {
            var tasks = new AccessChangeTaskApplicationService(db, approver);
            var task = await tasks.GetByIdAsync(taskId);
            Assert.Equal(3, task!.ApprovalRequirements.Count);
            foreach (var requirement in task.ApprovalRequirements.Take(2))
                Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApproveAsync(taskId, new(WorkflowId: requirement.WorkflowId))).Status);
            Assert.Equal("Conexión", (await db.TechnicalConnections.SingleAsync()).Name);
            Assert.Empty(await db.TechnicalConnectionParameters.Where(x => x.IsSensitive).ToArrayAsync());
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApproveAsync(taskId, new(WorkflowId: task.ApprovalRequirements[2].WorkflowId))).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await GovernedConnections(db).ApplyModelChangeByInternalTaskIdAsync(task.Id);
        }
        await using var verify = fixture.CreateContext();
        var connection = await verify.TechnicalConnections.SingleAsync();
        Assert.Equal("Configuración, estado y credencial", connection.Name); Assert.Equal("Inactive", connection.Status);
        Assert.Equal(CreationSecret, new SecretProtector().Unprotect((await verify.TechnicalConnectionParameters.SingleAsync(x => x.Key == "password")).Value));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CredentialOnlyReplacementUsesRotationPolicyAndRetainsItsSecretAfterFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(TechnicalConnection), 0);
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.SingleAsync();
            var result = await GovernedConnections(db).ReplaceCredentialsAsync(connection.PublicId,
                new() { RowVersion = connection.RowVersion, Values = new() { ["password"] = CreationSecret } });
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            Assert.Equal(ExecutionOperationTypes.RotateCredentials, task.OperationType);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new TechnicalConnectionConsoleApplicationService(db, new SecretProtector(), new FailingAudit(), modelTasks: ModelTasks(db));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyTechnicalModelThroughWorkerAsync(db, false, taskId, service));
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.Empty(await verify.TechnicalConnectionParameters.Where(x => x.IsSensitive).ToArrayAsync());
            Assert.NotNull(JsonNode.Parse((await verify.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson!)!["protectedCredentials"]);
        }
        await using (var db = fixture.CreateContext()) await ApplyTechnicalModelThroughWorkerAsync(db, false, taskId);
        await using var applied = fixture.CreateContext();
        Assert.Equal(CreationSecret, new SecretProtector().Unprotect((await applied.TechnicalConnectionParameters.SingleAsync(x => x.Key == "password")).Value));
    }

    private const string CreationSecret = "credencial-ficticia-de-alta-protegida";

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TechnicalCreationApplicationRollbackKeepsItsReservationAndCanRetry(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 0);
        var payload = await TechnicalCreationPayloadAsync(fixture, seed, connector, "Active");
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var result = connector ? await GovernedConnectors(db).CreateAsync(payload) : await GovernedConnections(db).CreateAsync(payload);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => connector
                ? new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), new FailingAudit(), modelTasks: ModelTasks(db)).ApplyModelChangeByInternalTaskIdAsync(taskId)
                : new TechnicalConnectionConsoleApplicationService(db, new SecretProtector(), new FailingAudit(), modelTasks: ModelTasks(db)).ApplyModelChangeByInternalTaskIdAsync(taskId));
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            if (connector)
            {
                Assert.True((await verify.Connectors.IgnoreQueryFilters().SingleAsync(x => x.Code == "ALTA-GOBERNADA")).CreationPending);
                Assert.Empty(await verify.ConnectorOperationConfigurations.ToArrayAsync());
            }
            else
            {
                Assert.True((await verify.TechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.Code == "ALTA-GOBERNADA")).CreationPending);
                Assert.Empty(await verify.TechnicalConnectionParameters.Where(x => x.IsSensitive).ToArrayAsync());
                Assert.NotNull(JsonNode.Parse((await verify.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson!)!["protectedCredentials"]);
            }
        }
        await using (var db = fixture.CreateContext()) await ApplyTechnicalModelAsync(db, connector, taskId);
        await using var applied = fixture.CreateContext();
        Assert.NotNull((await applied.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        if (connector) Assert.False((await applied.Connectors.SingleAsync(x => x.Code == "ALTA-GOBERNADA")).CreationPending);
        else Assert.False((await applied.TechnicalConnections.SingleAsync(x => x.Code == "ALTA-GOBERNADA")).CreationPending);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentTechnicalCreationReservesOneCodeAndOneProposal(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 0);
        var payload = await TechnicalCreationPayloadAsync(fixture, seed, connector, "Active");
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(firstDb, async ct =>
        {
            var result = connector ? await GovernedConnectors(firstDb).CreateAsync(payload, ct) : await GovernedConnections(firstDb).CreateAsync(payload, ct);
            registered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return result;
        }, default, System.Data.IsolationLevel.Serializable);
        await registered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var second = connector ? GovernedConnectors(secondDb).CreateAsync(payload) : GovernedConnections(secondDb).CreateAsync(payload);
        bool waited;
        try { await Task.Delay(150); waited = !second.IsCompleted; }
        finally { release.TrySetResult(); }
        Assert.Equal(UseCaseHttpStatus.Ok, (await first).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await second).Status);
        Assert.True(waited);
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal(1, connector ? await verify.Connectors.IgnoreQueryFilters().CountAsync(x => x.Code == "ALTA-GOBERNADA")
            : await verify.TechnicalConnections.IgnoreQueryFilters().CountAsync(x => x.Code == "ALTA-GOBERNADA"));
    }

    private static async Task<JsonElement> TechnicalCreationPayloadAsync(PartialUpdateSqlFixture fixture,
        (Guid Connection, Guid Connector) seed, bool connector, string status)
    {
        var put = connector ? await ConnectorPutAsync(fixture, seed.Connector) : await ConnectionPutAsync(fixture, seed.Connection);
        var payload = new JsonObject { ["code"] = "ALTA-GOBERNADA", ["name"] = "Alta completa", ["status"] = status,
            ["configurationJson"] = put["configuration"]!.DeepClone(),
            ["operationReason"] = connector ? "Incorporar un Conector para la prueba" : "Incorporar una Conexión Técnica para la prueba" };
        if (connector)
        {
            payload["technicalConnectionId"] = seed.Connection;
            payload["readOnlyMode"] = false; payload["supportsRemediation"] = true;
            await using var db = fixture.CreateContext();
            var operations = (await OperationsPutAsync(db, seed.Connector))["operations"]!.DeepClone();
            operations[0]!["timeoutSeconds"] = 121;
            payload["nativeOperations"] = operations;
        }
        else
        {
            payload["technicalPlatformId"] = put["technicalPlatformId"]!.DeepClone(); payload["type"] = put["type"]!.DeepClone();
            payload["credentials"] = new JsonObject { ["password"] = CreationSecret };
        }
        return JsonSerializer.SerializeToElement(payload, Json);
    }
}
