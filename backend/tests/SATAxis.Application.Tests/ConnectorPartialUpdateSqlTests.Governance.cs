using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TechnicalDefinitionWaitsForIndependentApprovalsAndAppliesTheWholeSaveOnce(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 1);
        Guid taskId;
        await using (var db = fixture.CreateContext())
        {
            var version = connector ? (await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).RowVersion
                : (await db.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection)).RowVersion;
            var changes = new JsonObject { ["name"] = "Definición completa aprobada", ["status"] = "Inactive" };
            if (connector)
            {
                var configuration = (await ConnectorPutAsync(fixture, seed.Connector))["configuration"]!.DeepClone();
                var operations = (await OperationsPutAsync(db, seed.Connector))["operations"]!.DeepClone();
                operations[0]!["timeoutSeconds"] = 105;
                configuration["nativeOperations"] = operations;
                changes["configuration"] = configuration;
            }
            var patchNode = JsonNode.Parse(Patch(Convert.ToBase64String(version), changes))!.AsObject();
            patchNode["operationReason"] = "Actualizar definición técnica y estado";
            var patch = JsonSerializer.SerializeToElement(patchNode);
            var result = connector ? await GovernedConnectors(db).PatchAsync(seed.Connector, patch)
                : await GovernedConnections(db).PatchAsync(seed.Connection, patch);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            taskId = JsonSerializer.SerializeToNode(result.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>();
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            using var taskPayload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal("Actualizar definición técnica y estado", taskPayload.RootElement.GetProperty("reason").GetString());
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.DoesNotContain("operationReason", snapshot.AfterJson, StringComparison.OrdinalIgnoreCase);
        }
        await using (var beforeApproval = fixture.CreateContext())
        {
            var task = await new AccessChangeTaskApplicationService(beforeApproval, approver).GetByIdAsync(taskId);
            Assert.Equal(2, task!.ApprovalRequirements.Count);
            Assert.Equal(2, task.ApprovalRequirements.Select(x => x.WorkflowId).Distinct().Count());
            var approverId = await beforeApproval.SysUsers.Where(x => x.PublicId == approver.SysUserPublicId).Select(x => x.Id).SingleAsync();
            Assert.Equal(2, await beforeApproval.UserNotifications.CountAsync(x => x.RecipientSysUserId == approverId
                && x.Occurrence.SourceId == taskId && x.Occurrence.Kind == "ApprovalPending"));
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(beforeApproval, approver)
                .ApproveAsync(taskId, new(WorkflowId: task.ApprovalRequirements[0].WorkflowId))).Status);
        }
        await using (var partial = fixture.CreateContext())
        {
            var id = await partial.ExecutionQueueItems.Where(x => x.PublicId == taskId).Select(x => x.Id).SingleAsync();
            await partial.ExecutionQueueItems.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, "Running"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyTechnicalModelAsync(partial, connector, id));
        }
        await using (var unchanged = fixture.CreateContext())
        {
            Assert.Equal(connector ? "Conector" : "Conexión", connector
                ? (await unchanged.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).Name
                : (await unchanged.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection)).Name);
            Assert.Empty(await unchanged.ConnectorOperationConfigurations.ToArrayAsync());
            await unchanged.ExecutionQueueItems.Where(x => x.PublicId == taskId).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, "Paused"));
            var service = new AccessChangeTaskApplicationService(unchanged, approver);
            var task = await service.GetByIdAsync(taskId);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApproveAsync(taskId, new(WorkflowId: task!.ApprovalRequirements[1].WorkflowId))).Status);
        }
        await using (var apply = fixture.CreateContext())
        {
            var item = await apply.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            item.Status = "Running"; await apply.SaveChangesAsync();
            await ApplyTechnicalModelAsync(apply, connector, item.Id);
            await ApplyTechnicalModelAsync(apply, connector, item.Id);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("Definición completa aprobada", connector ? (await verify.Connectors.SingleAsync()).Name : (await verify.TechnicalConnections.SingleAsync()).Name);
        Assert.Equal("Inactive", connector ? (await verify.Connectors.SingleAsync()).Status : (await verify.TechnicalConnections.SingleAsync()).Status);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        if (connector) Assert.Contains(await verify.ConnectorOperationConfigurations.ToArrayAsync(), x => x.TimeoutSeconds == 105);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectionAndCredentialsShareAProtectedProposalWithoutApplyingOnePartEarly(bool tamper)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(TechnicalConnection), 0);
        const string secret = "credencial-ficticia-conjunta-no-publicar";
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var put = await ConnectionPutAsync(fixture, seed.Connection);
            put["configuration"]!["sqlServer"] = "corregido.invalid";
            put["credentials"] = new JsonObject { ["password"] = secret };
            put["operationReason"] = "Corregir destino y credencial técnica";
            var result = await GovernedConnections(db).UpdateAsync(seed.Connection, put.Deserialize<PutTechnicalConnectionRequest>(Json)!);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(result.Value, Json));
            Assert.DoesNotContain("\"protectedCredentials\":", JsonSerializer.Serialize(result.Value, Json));
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            Assert.DoesNotContain(secret, task.PayloadJson);
            var publicTask = JsonSerializer.Serialize(await ModelTasks(db).GetByIdAsync(task.PublicId), Json);
            Assert.DoesNotContain(secret, publicTask);
            Assert.DoesNotContain("protectedCredentials\"", publicTask);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.DoesNotContain(secret, snapshot.BeforeJson + snapshot.AfterJson + snapshot.ApplicationCheckpointJson);
            var cipher = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!["protectedCredentials"]!.GetValue<string>();
            Assert.True(new SecretProtector().IsProtected(cipher));
            Assert.DoesNotContain(cipher, JsonSerializer.Serialize(result.Value, Json));
            Assert.DoesNotContain(cipher, publicTask);
            Assert.Empty(await db.TechnicalConnectionParameters.Where(x => x.IsSensitive).ToArrayAsync());
            Assert.Contains("mal-cargado.invalid", (await db.TechnicalConnections.SingleAsync()).ConfigurationJson);
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(await db.AuditLogs.ToArrayAsync(), Json));
            if (tamper)
            {
                var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!.AsObject();
                state["protectedCredentials"] = new SecretProtector().Protect("{\"password\":\"otra-credencial-ficticia\"}");
                snapshot.ApplicationCheckpointJson = state.ToJsonString();
            }
            task.Status = "Running"; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            if (tamper) await Assert.ThrowsAsync<InvalidOperationException>(() => GovernedConnections(db).ApplyModelChangeByInternalTaskIdAsync(taskId));
            else
            {
                await GovernedConnections(db).ApplyModelChangeByInternalTaskIdAsync(taskId);
                await GovernedConnections(db).ApplyModelChangeByInternalTaskIdAsync(taskId);
            }
        }
        await using var verify = fixture.CreateContext();
        if (tamper)
        {
            Assert.Contains("mal-cargado.invalid", (await verify.TechnicalConnections.SingleAsync()).ConfigurationJson);
            Assert.Empty(await verify.TechnicalConnectionParameters.Where(x => x.IsSensitive).ToArrayAsync());
        }
        else
        {
            Assert.Contains("corregido.invalid", (await verify.TechnicalConnections.SingleAsync()).ConfigurationJson);
            Assert.Equal(secret, new SecretProtector().Unprotect((await verify.TechnicalConnectionParameters.SingleAsync(x => x.Key == "password")).Value));
            Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Null(JsonNode.Parse((await verify.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson!)!["protectedCredentials"]);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativeOperationEndpointUsesTheConnectorAttributePolicyAndVersionsItsAggregate()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 0);
        byte[] before;
        await using (var db = fixture.CreateContext())
        {
            var request = await OperationsPutAsync(db, seed.Connector); before = (await db.Connectors.SingleAsync()).RowVersion.ToArray();
            request["reason"] = "Ajustar el tiempo de espera de la operación independiente";
            request["operations"]![0]!["timeoutSeconds"] = 130;
            var service = new ConnectorOperationConfigurationService(db, PartialUpdateSqlFixture.Audit(db), ModelTasks(db));
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ReplaceAsync(seed.Connector, request.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
            Assert.Empty(await db.ConnectorOperationConfigurations.ToArrayAsync());
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Lifecycle(db).DeleteConnectorAsync(seed.Connector)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = "Running"; await db.SaveChangesAsync();
            var service = new ConnectorOperationConfigurationService(db, PartialUpdateSqlFixture.Audit(db), ModelTasks(db));
            await service.ApplyModelChangeByInternalTaskIdAsync(task.Id);
            await service.ApplyModelChangeByInternalTaskIdAsync(task.Id);
        }
        await using var verify = fixture.CreateContext();
        Assert.NotEqual(before, (await verify.Connectors.SingleAsync()).RowVersion);
        Assert.Contains(await verify.ConnectorOperationConfigurations.ToArrayAsync(), x => x.TimeoutSeconds == 130);
        var audit = await verify.AuditLogs.SingleAsync(x => x.Action == "UpdateConnectorOperationConfiguration");
        Assert.Equal("Ajustar el tiempo de espera de la operación independiente", audit.Justification);
        using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
        Assert.Equal((await verify.ExecutionQueueItems.SingleAsync()).PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task TechnicalApplicationEventsReuseTheCapturedHumanContext(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var actor = await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 0);
        const string reason = "Corregir la configuración técnica conservando el autor del pedido";
        Guid taskId;
        await using (var db = fixture.CreateContext())
        {
            var tasks = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
            var version = connector ? (await db.Connectors.SingleAsync()).RowVersion : (await db.TechnicalConnections.SingleAsync()).RowVersion;
            var changes = new JsonObject { ["description"] = "Descripción técnica corregida" };
            if (connector)
            {
                var operations = (await OperationsPutAsync(db, seed.Connector))["operations"]!.DeepClone();
                operations[0]!["timeoutSeconds"] = 127;
                changes["configuration"] = new JsonObject { ["nativeOperations"] = operations };
            }
            var payload = JsonSerializer.SerializeToElement(new { rowVersion = version, operationReason = reason, changes }, Json);
            var result = connector
                ? await new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), PartialUpdateSqlFixture.Audit(db), modelTasks: tasks).PatchAsync(seed.Connector, payload)
                : await new TechnicalConnectionConsoleApplicationService(db, new SecretProtector(), PartialUpdateSqlFixture.Audit(db), modelTasks: tasks).PatchAsync(seed.Connection, payload);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            taskId = JsonSerializer.SerializeToNode(result.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>();
        }
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await ApplyTechnicalModelAsync(db, connector, task.Id);
            await ApplyTechnicalModelAsync(db, connector, task.Id);
        }
        await using var verify = fixture.CreateContext();
        var entityType = connector ? nameof(Connector) : nameof(TechnicalConnection);
        var events = await verify.AuditLogs.Where(x => x.TargetEntityType == entityType
            && (x.Action == "Update" || connector && x.Action == "UpdateConnectorOperationConfiguration")).ToArrayAsync();
        Assert.Equal(connector ? 2 : 1, events.Length);
        foreach (var entry in events)
        {
            Assert.Equal(reason, entry.Justification);
            using var context = JsonDocument.Parse(entry.OperationReasonContextJson);
            Assert.Equal("HumanReused", context.RootElement.GetProperty("origin").GetString());
            Assert.Equal(actor.SysUserPublicId, context.RootElement.GetProperty("authorUserId").GetGuid());
            Assert.Equal(actor.SysUserPublicId, context.RootElement.GetProperty("initiatorUserId").GetGuid());
            Assert.Equal(taskId, context.RootElement.GetProperty("originTaskId").GetGuid());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingTechnicalDefinitionKeepsQueueHeartbeatWritableInsideAnOpenBusinessTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 0);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync();
            var patch = JsonSerializer.SerializeToElement(new { rowVersion = connector.RowVersion, changes = new { name = "Pendiente" } }, Json);
            Assert.Equal(UseCaseHttpStatus.Ok, (await GovernedConnectors(db).PatchAsync(seed.Connector, patch)).Status);
        }
        await using var transaction = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(transaction, async ct =>
        {
            var connector = await transaction.Connectors.SingleAsync(x => x.PublicId == seed.Connector, ct);
            Assert.True(await TechnicalConfigurationModelCommand.HasPendingAsync(transaction, nameof(Connector), connector.Id, null, ct));
            await using var heartbeat = fixture.CreateContext();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.ExecuteUpdateAsync(x => x.SetProperty(p => p.ProgressPercent, 25)
                .SetProperty(p => p.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(5)), deadline.Token));
            Assert.True(await TechnicalConfigurationModelCommand.HasPendingAsync(transaction, nameof(Connector), connector.Id, null, ct));
            return true;
        }, default, System.Data.IsolationLevel.Serializable);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TechnicalDefinitionRollsBackEveryPartAfterAnApplicationFailureAndCanRetryTheSameProposal(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, connector ? nameof(Connector) : nameof(TechnicalConnection), 0);
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var put = connector ? await ConnectorPutAsync(fixture, seed.Connector) : await ConnectionPutAsync(fixture, seed.Connection);
            put["name"] = "Definición recuperada"; put["status"] = "Inactive";
            if (connector)
            {
                var operations = (await OperationsPutAsync(db, seed.Connector))["operations"]!.DeepClone();
                operations[0]!["timeoutSeconds"] = 140;
                put["configuration"]!["nativeOperations"] = operations;
            }
            else
            {
                put["configuration"]!["sqlServer"] = "destino-recuperado.invalid";
                put["credentials"] = new JsonObject { ["password"] = "credencial-ficticia-recuperada" };
            }
            var result = connector ? await GovernedConnectors(db).UpdateAsync(seed.Connector, put.Deserialize<PutConnectorRequest>(Json)!)
                : await GovernedConnections(db).UpdateAsync(seed.Connection, put.Deserialize<PutTechnicalConnectionRequest>(Json)!);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            task.Status = "Running"; await db.SaveChangesAsync();
        }
        await using (var fail = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => connector
                ? new ConnectorConsoleApplicationService(fail, null!, new SecretProtector(), new FailingAudit())
                    .ApplyModelChangeByInternalTaskIdAsync(taskId)
                : new TechnicalConnectionConsoleApplicationService(fail, new SecretProtector(), new FailingAudit())
                    .ApplyModelChangeByInternalTaskIdAsync(taskId));
        }
        await using (var unchanged = fixture.CreateContext())
        {
            Assert.Equal("Conector", (await unchanged.Connectors.SingleAsync()).Name);
            Assert.Equal("Conexión", (await unchanged.TechnicalConnections.SingleAsync()).Name);
            Assert.Equal("Active", (await unchanged.Connectors.SingleAsync()).Status);
            Assert.Equal("Active", (await unchanged.TechnicalConnections.SingleAsync()).Status);
            Assert.Contains("mal-cargado.invalid", (await unchanged.TechnicalConnections.SingleAsync()).ConfigurationJson);
            Assert.Empty(await unchanged.ConnectorOperationConfigurations.ToArrayAsync());
            Assert.Empty(await unchanged.TechnicalConnectionParameters.Where(x => x.IsSensitive).ToArrayAsync());
            Assert.Null((await unchanged.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            await ApplyTechnicalModelAsync(unchanged, connector, taskId);
        }
        await using var verify = fixture.CreateContext();
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal("Definición recuperada", connector ? (await verify.Connectors.SingleAsync()).Name : (await verify.TechnicalConnections.SingleAsync()).Name);
        if (connector) Assert.Contains(await verify.ConnectorOperationConfigurations.ToArrayAsync(), x => x.TimeoutSeconds == 140);
        else
        {
            Assert.Contains("destino-recuperado.invalid", (await verify.TechnicalConnections.SingleAsync()).ConfigurationJson);
            Assert.Equal("credencial-ficticia-recuperada", new SecretProtector().Unprotect((await verify.TechnicalConnectionParameters.SingleAsync(x => x.Key == "password")).Value));
        }
    }

    private static AccessChangeTaskApplicationService ModelTasks(SataxisDbContext db)
        => new(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db));
    private static ConnectorConsoleApplicationService GovernedConnectors(SataxisDbContext db)
        => new(db, null!, new SecretProtector(), PartialUpdateSqlFixture.Audit(db), modelTasks: ModelTasks(db),
            retentionQueue: new SATAxis.Infrastructure.Services.ExecutionQueueService(db));
    private static TechnicalConnectionConsoleApplicationService GovernedConnections(SataxisDbContext db)
        => new(db, new SecretProtector(), PartialUpdateSqlFixture.Audit(db), modelTasks: ModelTasks(db));
    private static Task ApplyTechnicalModelAsync(SataxisDbContext db, bool connector, long id)
        => ApplyTechnicalModelThroughWorkerAsync(db, connector, id);

    private static async Task<TechnicalApprover> ConfigureTechnicalGovernanceAsync(PartialUpdateSqlFixture fixture, string entityType, int approvals)
    {
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "aprobador-configuracion", DisplayName = "Aprobador de configuración", IsActive = true };
        var role = await db.SysRoles.SingleOrDefaultAsync(x => x.Code == SysRoleCodes.SuperAdministrator)
            ?? new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración de prueba", IsActive = true };
        db.Add(user);
        if (role.Id == 0) db.Add(role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        foreach (var policy in await db.ActionGovernancePolicies.Where(x => x.EntityType == entityType).ToArrayAsync())
        {
            policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = approvals;
            policy.ApprovalLevels = approvals == 0 ? [] : [new() { UserId = user.PublicId, Label = "Aprobación técnica" }];
        }
        await db.SaveChangesAsync();
        return new TechnicalApprover(user.PublicId);
    }

    private sealed class TechnicalApprover(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public Guid? ModelSubmissionKey { get; init; }
        public string Username => "aprobador-configuracion";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de gobierno técnico";
        public string CorrelationId => "prueba-gobierno-tecnico";
        public string RequestPath => "/api/accesschangetasks";
        public string HttpMethod => "POST";
    }
}
