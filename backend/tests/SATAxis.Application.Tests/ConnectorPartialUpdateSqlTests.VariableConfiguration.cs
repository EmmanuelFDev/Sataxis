using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionOptionalConfigurationKeysWaitForApprovalAndSupportLaterRemoval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(TechnicalConnection), 1);
        // El segundo guardado se rechaza; el tercero retira la opción aprobada en el primero.
        foreach (var step in new[] { 0, 1, 2 })
        {
            var before = await ConnectionPutAsync(fixture, seed.Connection);
            var proposedConfiguration = before["configuration"]!.DeepClone().AsObject();
            if (step == 0) proposedConfiguration["sqlEncrypt"] = true;
            else proposedConfiguration["sqlEncrypt"] = null;
            Guid taskId;
            await using (var request = fixture.CreateContext())
            {
                var patch = JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"]!.GetValue<string>(),
                    operationReason = "Ajustar una opción de la Conexión Técnica",
                    changes = new { configuration = proposedConfiguration } }, Json);
                var saved = await GovernedConnections(request).PatchAsync(seed.Connection, patch);
                Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
                taskId = JsonSerializer.SerializeToNode(saved.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>();
            }
            Assert.True(JsonNode.DeepEquals(before, await ConnectionPutAsync(fixture, seed.Connection)));
            await using (var decision = fixture.CreateContext())
            {
                var tasks = new AccessChangeTaskApplicationService(decision, approver);
                var task = await tasks.GetByIdAsync(taskId);
                var flow = Assert.Single(task!.ApprovalRequirements);
                Assert.True(flow.CanApprove);
                var result = step == 1
                    ? await tasks.RejectAsync(taskId, new("Se conserva la opción vigente.", WorkflowId: flow.WorkflowId))
                    : await tasks.ApproveAsync(taskId, new(WorkflowId: flow.WorkflowId));
                Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            }
            if (step == 1)
            {
                Assert.True(JsonNode.DeepEquals(before, await ConnectionPutAsync(fixture, seed.Connection)));
                continue;
            }
            await using (var execution = fixture.CreateContext())
            {
                var task = await execution.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
                task.Status = ExecutionQueueStatuses.Running; await execution.SaveChangesAsync();
                await ApplyTechnicalModelAsync(execution, false, task.Id);
                // El handler aplica el comando; el coordinador de la cola cierra el trabajo.
                task.Status = ExecutionQueueStatuses.Completed; await execution.SaveChangesAsync();
            }
            var after = await ConnectionPutAsync(fixture, seed.Connection);
            if (step == 2) proposedConfiguration.Remove("sqlEncrypt"); // La propuesta normalizada ya no contiene el marcador de baja.
            Assert.True(JsonNode.DeepEquals(proposedConfiguration, after["configuration"]));
            await using var verify = fixture.CreateContext();
            var internalTaskId = await verify.ExecutionQueueItems.Where(x => x.PublicId == taskId).Select(x => x.Id).SingleAsync();
            Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == internalTaskId)).AppliedAt);
            Assert.Empty(await verify.TechnicalConnectionParameters.ToArrayAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionInvalidConfigurationDoesNotReportAnAuthenticationFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var before = await ConnectionPutAsync(fixture, seed.Connection);
        var configuration = before["configuration"]!.DeepClone().AsObject();
        configuration["sqlEncrypt"] = "indicador inválido";
        await using var db = fixture.CreateContext();
        var patch = JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"]!.GetValue<string>(),
            changes = new { configuration } }, Json);
        var result = await GovernedConnections(db).PatchAsync(seed.Connection, patch);
        Assert.Equal(UseCaseHttpStatus.BadRequest, result.Status);
        Assert.Equal("La edición de la Conexión Técnica contiene valores no válidos.",
            JsonSerializer.SerializeToNode(result.Value, Json)!["message"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before, await ConnectionPutAsync(fixture, seed.Connection)));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorMetadataAfterAnApprovedOperationUsesItsOwnReason()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 1);
        await using (var request = fixture.CreateContext())
        {
            var before = await ConnectorPutAsync(fixture, seed.Connector);
            var configuration = before["configuration"]!.DeepClone().AsObject();
            var operations = (await OperationsPutAsync(request, seed.Connector))["operations"]!.DeepClone();
            operations[0]!["timeoutSeconds"] = 105;
            configuration["nativeOperations"] = operations;
            var saved = await GovernedConnectors(request).PatchAsync(seed.Connector,
                JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"],
                    operationReason = "Corregir el tiempo de espera de operaciones", changes = new { configuration } }, Json));
            Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
            await ApproveAndCompleteOptionalConnectorChangeAsync(fixture, approver,
                JsonSerializer.SerializeToNode(saved.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>());
        }
        await using (var request = fixture.CreateContext())
        {
            var before = await ConnectorPutAsync(fixture, seed.Connector);
            var withoutReason = await GovernedConnectors(request).PatchAsync(seed.Connector,
                JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"],
                    changes = new { name = "Conector después del mantenimiento" } }, Json));
            Assert.Equal(UseCaseHttpStatus.BadRequest, withoutReason.Status);
            var saved = await GovernedConnectors(request).PatchAsync(seed.Connector,
                JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"],
                    operationReason = "Actualizar el nombre tras el mantenimiento",
                    changes = new { name = "Conector después del mantenimiento" } }, Json));
            Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
            await ApproveAndCompleteOptionalConnectorChangeAsync(fixture, approver,
                JsonSerializer.SerializeToNode(saved.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>());
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("Conector después del mantenimiento", (await verify.Connectors.SingleAsync()).Name);
        Assert.Contains(await verify.ConnectorOperationConfigurations.ToArrayAsync(), x => x.TimeoutSeconds == 105);
        Assert.Equal(2, await verify.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnusedConnectorCanGovernConnectionChangesThatAddAndRemoveOptionalLdapFields()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 1);
        Guid ldapId;
        await using (var setup = fixture.CreateContext())
        {
            var original = await setup.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
            var ldap = new TechnicalConnection { Code = "LDAP-OPCIONAL", Name = "LDAP de prueba", Status = "Active",
                Type = TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalPlatformId = original.TechnicalPlatformId,
                ConfigurationJson = "{\"host\":\"prueba.invalid\",\"baseDn\":\"OU=Prueba,DC=invalid\"}" };
            setup.Add(ldap); await setup.SaveChangesAsync(); ldapId = ldap.PublicId;
        }
        foreach (var ldap in new[] { true, false })
        {
            var before = await ConnectorPutAsync(fixture, seed.Connector);
            var configuration = before["configuration"]!.DeepClone().AsObject();
            configuration["baseDn"] = ldap ? "OU=Prueba,DC=invalid" : null;
            configuration["userFilter"] = ldap ? ConnectorLdapSearchConfiguration.UserFilter : null;
            var target = ldap ? ldapId : seed.Connection;
            Guid taskId;
            await using (var request = fixture.CreateContext())
            {
                var saved = await GovernedConnectors(request).PatchAsync(seed.Connector,
                    JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"],
                        operationReason = "Cambiar campos LDAP y destino del Conector",
                        changes = new { technicalConnectionId = target, configuration } }, Json));
                Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
                taskId = JsonSerializer.SerializeToNode(saved.Value, Json)!["governedTask"]!["id"]!.GetValue<Guid>();
            }
            await using (var pending = fixture.CreateContext())
                Assert.Equal(ldap ? seed.Connection : ldapId, await pending.Connectors
                    .Where(x => x.PublicId == seed.Connector).Select(x => x.TechnicalConnection.PublicId).SingleAsync());
            await ApproveAndCompleteOptionalConnectorChangeAsync(fixture, approver, taskId);
            await using var verify = fixture.CreateContext();
            Assert.Equal(target, await verify.Connectors.Where(x => x.PublicId == seed.Connector)
                .Select(x => x.TechnicalConnection.PublicId).SingleAsync());
            Assert.Empty(await verify.AccountTechnicalConnections.ToArrayAsync());
            Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, true), InlineData(false, true), InlineData(true, false), InlineData(false, false)]
    public async Task TechnicalModelSnapshotsRequireTheCompleteDeclaredDtoForBothPhotos(bool connector, bool unknownField)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var before = connector ? await ConnectorPutAsync(fixture, seed.Connector) : await ConnectionPutAsync(fixture, seed.Connection);
        if (unknownField) before["unknownDefinitionField"] = true;
        else before.Remove("code");
        var after = before.DeepClone().AsObject(); after["name"] = "Propuesta con contrato inválido";
        await using var db = fixture.CreateContext();
        var entityId = connector ? (await db.Connectors.SingleAsync()).Id : (await db.TechnicalConnections.SingleAsync()).Id;
        var result = await ModelTasks(db).PrepareEntityAsync(new(connector ? nameof(Connector) : nameof(TechnicalConnection), entityId,
            ExecutionQueueTypes.TechnicalCatalogLifecycle, ExecutionOperationTypes.UpdateAttributes,
            "Validar contrato completo", "No admitir propiedades inventadas en las fotografías.",
            before.ToJsonString(), after.ToJsonString(), [], OperationVariant: connector ? "ConnectorModel" : "TechnicalConnectionModel"));
        Assert.Equal(UseCaseHttpStatus.BadRequest, result.Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
    }

    private static async Task ApproveAndCompleteOptionalConnectorChangeAsync(
        PartialUpdateSqlFixture fixture, TechnicalApprover approver, Guid taskId)
    {
        await using var db = fixture.CreateContext();
        var tasks = new AccessChangeTaskApplicationService(db, approver);
        var task = await tasks.GetByIdAsync(taskId);
        var flow = Assert.Single(task!.ApprovalRequirements);
        Assert.True(flow.CanApprove);
        Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApproveAsync(taskId, new(WorkflowId: flow.WorkflowId))).Status);
        var queued = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        queued.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await ApplyTechnicalModelAsync(db, true, queued.Id);
        db.ChangeTracker.Clear();
        queued = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        queued.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
    }
}
