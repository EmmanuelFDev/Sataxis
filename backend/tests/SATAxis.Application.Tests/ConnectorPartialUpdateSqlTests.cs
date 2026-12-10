using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ResetCommonOperationsRetainsHistoryAndRollsBackOnAuditFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        {
            await using var db = fixture.CreateContext();
            var request = await OperationsPutAsync(db, seed.Connector);
            request["operations"]![0]!["timeoutSeconds"] = 120;
            request["operations"]![1]!["executionMode"] = "Unavailable";
            Assert.Equal(UseCaseHttpStatus.Ok, (await ContractOperations(db)
                .ReplaceAsync(seed.Connector, request.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
        }
        JsonObject reset;
        await using (var db = fixture.CreateContext())
        {
            reset = await OperationsPutAsync(db, seed.Connector);
            reset["operations"] = new JsonArray();
            await ContractOperations(db, new FailingAudit()).ReplaceAsync(seed.Connector, reset.Deserialize<PutConnectorOperationsRequest>(Json)!);
            var failure = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.Status == ModelChangeRequestStatuses.Failed);
            Assert.Equal(UseCaseHttpStatus.Ok, (await ContractTasks(db, PartialUpdateSqlFixture.Audit(db))
                .RevertAsync(failure.PublicId, "Retirar el intento de prueba", default)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(5, await db.ConnectorOperationConfigurations.CountAsync());
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "UpdateConnectorOperationConfiguration"));
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsController(null!, null!, ContractOperations(db),
                Lifecycle(db), new CrudService<Connector>(db, PartialUpdateSqlFixture.Audit(db)), null!);
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/connectors/{seed.Connector}/operationconfigurations";
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, reset.ToJsonString()));
        await using (var db = fixture.CreateContext())
        {
            var service = ContractOperations(db);
            var permissions = await service.GetAsync(seed.Connector);
            Assert.All(permissions, operation => { Assert.Equal("ConnectorType", operation.Source); Assert.Equal(60, operation.TimeoutSeconds); });
            Assert.All(permissions.Where(operation => operation.OperationType != "Rollback"), operation => {
                Assert.Equal("Automatic", operation.ExecutionMode); Assert.Equal(1, operation.MaxRetries);
            });
            Assert.Equal(0, await db.ConnectorOperationConfigurations.CountAsync());
            Assert.Equal(5, await db.ConnectorOperationConfigurations.IgnoreQueryFilters().CountAsync(row => row.IsDeleted));
            Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Action == "UpdateConnectorOperationConfiguration"));
            reset = await OperationsPutAsync(db, seed.Connector); reset["operations"] = new JsonArray();
        }
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, reset.ToJsonString()));
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Action == "UpdateConnectorOperationConfiguration"));
            var request = await OperationsPutAsync(db, seed.Connector);
            request["operations"]![0]!["timeoutSeconds"] = 95;
            Assert.Equal(UseCaseHttpStatus.Ok, (await ContractOperations(db)
                .ReplaceAsync(seed.Connector, request.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(5, await db.ConnectorOperationConfigurations.CountAsync());
            Assert.Equal(10, await db.ConnectorOperationConfigurations.IgnoreQueryFilters().CountAsync());
            var capabilities = await ContractOperations(db).GetCapabilitiesAsync(seed.Connector);
            Assert.NotNull(capabilities);
            Assert.Equal(5, capabilities.OperationDefaults.Count);
            Assert.Equal(95, capabilities.OperationDefaults.Single(x => x.OperationType == "Query").TimeoutSeconds);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MechanismParametersCanChangeWithHistoryButItsTypeAndRemovalRemainProtected()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Tabla", Kind = "SqlEntitlementTable",
            Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
            connection.Type = "SqlServer";
            var connector = await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "Native", mechanisms = new[] { mechanism } }, Json);
            var application = new BusinessApplication { Code = "MECHANISM-HISTORY", Name = "Historia" };
            db.Add(application); await db.SaveChangesAsync();
            db.Add(new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "HISTORICAL-ROLE", Name = "Rol histórico", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, IsDeleted = true });
            await db.SaveChangesAsync();
        }
        foreach (var proposed in new[] { Array.Empty<ConnectorAccessMechanismConfiguration>(), new[] { mechanism with { Kind = "SqlDatabaseRole" } } })
        {
            await using var db = fixture.CreateContext();
            var connector = await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            var patch = JsonSerializer.SerializeToElement(new { rowVersion = connector.RowVersion, changes = new {
                configuration = new PutConnectorConfigurationRequest { Mechanisms = proposed } } }, Json);
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Connectors(db).PatchAsync(seed.Connector, patch)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            var patch = JsonSerializer.SerializeToElement(new { rowVersion = connector.RowVersion, changes = new {
                configuration = new PutConnectorConfigurationRequest { Mechanisms = [mechanism with { Name = "Histórico", Table = "AccesosCorregidos", Enabled = false }] } } }, Json);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Connectors(db).PatchAsync(seed.Connector, patch)).Status);
            await FinishTechnicalConfigurationAsync(db);
        }
        await using var verification = fixture.CreateContext();
        var saved = ConnectorAccessMechanisms.Read(await verification.Connectors.SingleAsync(x => x.PublicId == seed.Connector));
        Assert.Equal("AccesosCorregidos", Assert.Single(saved).Table); Assert.False(saved[0].Enabled);
        Assert.True(await verification.TechnicalRoles.IgnoreQueryFilters().AnyAsync(x => x.AccessMechanismId == mechanism.Id && x.IsDeleted));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionWithResourcesAllowsDestinationMaintenanceAndCredentialRotation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var setup = fixture.CreateContext())
        {
            var connectionId = await setup.TechnicalConnections.Where(x => x.PublicId == seed.Connection)
                .Select(x => x.Id).SingleAsync();
            setup.Add(new TechnicalAccessResource
            {
                Code = "RESOURCE-CONNECTION-LOCK",
                TechnicalConnectionId = connectionId
            });
            await setup.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.Include(x => x.TechnicalPlatform)
                .SingleAsync(x => x.PublicId == seed.Connection);
            var redirected = new PutTechnicalConnectionRequest
            {
                RowVersion = connection.RowVersion, Code = connection.Code, Name = connection.Name,
                Type = connection.Type, TechnicalPlatformId = connection.TechnicalPlatform!.PublicId,
                Status = connection.Status, Description = connection.Description,
                Configuration = JsonSerializer.SerializeToElement(new { host = "other.invalid" })
            };
            var result = await Connections(db).UpdateAsync(seed.Connection, redirected);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            await FinishTechnicalConfigurationAsync(db);
        }
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
            Assert.Equal("{\"host\":\"other.invalid\"}", connection.ConfigurationJson);
            var result = await Connections(db).ReplaceCredentialsAsync(seed.Connection,
                new ReplaceTechnicalConnectionCredentialsRequest
                {
                    RowVersion = connection.RowVersion, Values = new() { ["password"] = "credencial-ficticia" }
                });
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            await FinishTechnicalConfigurationAsync(db);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("credencial-ficticia", new SecretProtector().Unprotect((await verify.TechnicalConnectionParameters.SingleAsync()).Value));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionHttpUsesItsOwnVersionedContractAndSeparateCredentials()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(db, PartialUpdateSqlFixture.Audit(db)), null!, Connections(db), Lifecycle(db));
        });
        var route = $"/api/technicalconnections/{seed.Connection}";
        var put = await ConnectionPutAsync(fixture, seed.Connection);
        var version = put["rowVersion"]!.GetValue<string>();
        await AssertStrictHttpAsync(fixture, route, put);
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        foreach (var configuration in new[] { "{\"password\":\"ficticia\"}", "{\"sqlServer\":\"ajeno\"}", "{\"host\":{\"password\":\"ficticia\"}}", "{\"port\":0}", "{\"useSsl\":\"false\"}", "{\"ldapAuthentication\":\"Basic\",\"useSsl\":false}" })
            Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, new() { ["configuration"] = JsonNode.Parse(configuration) })));
        const string secret = "credencial-ficticia-sql-exclusiva";
        var credentials = new JsonObject { ["rowVersion"] = version, ["values"] = new JsonObject { ["password"] = secret } };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials", credentials.ToJsonString()));
        var afterCredential = await ConnectionPutAsync(fixture, seed.Connection);
        var credentialVersion = afterCredential["rowVersion"]!.GetValue<string>();
        Assert.NotEqual(version, credentialVersion);
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, new() { ["name"] = "Anterior" })));
        credentials["rowVersion"] = credentialVersion;
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials", credentials.ToJsonString()));
        Assert.Equal(credentialVersion, (await ConnectionPutAsync(fixture, seed.Connection))["rowVersion"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(credentialVersion, new() { ["description"] = "" })));
        await using var verify = fixture.CreateContext();
        var entity = await verify.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        Assert.Equal("", entity.Description);
        Assert.Equal("{\"host\":\"example.invalid\"}", entity.ConfigurationJson);
        var stored = await verify.TechnicalConnectionParameters.SingleAsync();
        Assert.Equal(secret, new SecretProtector().Unprotect(stored.Value));
        Assert.DoesNotContain(secret, stored.Value);
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(await Connections(verify).GetOperationalListAsync(1, 20)));
        var audits = await verify.AuditLogs.ToListAsync();
        Assert.Equal(2, audits.Count(IsTechnicalConfigurationApplicationAudit));
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(audits));
        Assert.Contains(audits, value => value.NewValuesJson.Contains("description"));
        await AssertCompletedConfigurationJobsAsync(verify, 1);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorApplicationCodeRoundTripsThroughCreatePutPatchAndPreservesHiddenValues()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsOperationalController(Connectors(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/connectors/{seed.Connector}";

        foreach (var type in new[] { TechnicalConnectionTypes.SqlServer, TechnicalConnectionTypes.PowerShell,
                     TechnicalConnectionTypes.CommandLine, TechnicalConnectionTypes.ActiveDirectoryLdap })
        {
            await using (var setup = fixture.CreateContext())
            {
                var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
                connection.Type = type;
                var connector = await setup.Connectors.SingleAsync(value => value.PublicId == seed.Connector);
                var identityConfiguration = JsonNode.Parse(connector.OperationalConfigurationJson)!.AsObject();
                identityConfiguration["accountSource"] = type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine ? "Custom" : "Native";
                identityConfiguration["lookupByNameCommandTemplate"] = type == TechnicalConnectionTypes.CommandLine
                    ? "{\"executable\":\"C:\\\\Pruebas\\\\Adaptador.exe\",\"arguments\":[\"buscar-nombre\"]}" : "consulta-por-nombre";
                identityConfiguration["lookupByExternalIdCommandTemplate"] = type == TechnicalConnectionTypes.CommandLine
                    ? "{\"executable\":\"C:\\\\Pruebas\\\\Adaptador.exe\",\"arguments\":[\"buscar-id\"]}" : "consulta-por-id";
                connector.OperationalConfigurationJson = identityConfiguration.ToJsonString();
                await setup.SaveChangesAsync();
            }
            var code = "APP_" + type;
            var put = await ConnectorPutAsync(fixture, seed.Connector);
            var configuration = put["configuration"]!.DeepClone().AsObject();
            configuration["applicationCode"] = code;
            Assert.True(HttpStatusCode.OK == await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
                Patch(put["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = configuration })), fixture.LastResponseBody);

            await using (var verify = fixture.CreateContext())
            {
                var entity = await verify.Connectors.SingleAsync(value => value.PublicId == seed.Connector);
                Assert.Equal(code, JsonNode.Parse(entity.OperationalConfigurationJson)!["applicationCode"]!.GetValue<string>());
                Assert.Contains($"\"applicationCode\":\"{code}\"", JsonSerializer.Serialize(await Connectors(verify).GetOperationalListAsync(1, 20), Json));
                var connection = await verify.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
                Assert.Equal("{\"host\":\"example.invalid\"}", connection.ConfigurationJson);
            }

            put = await ConnectorPutAsync(fixture, seed.Connector);
            Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
                Patch(put["rowVersion"]!.GetValue<string>(), new() { ["name"] = "Conector " + type })));
            put = await ConnectorPutAsync(fixture, seed.Connector);
            Assert.Equal(code, put["configuration"]!["applicationCode"]!.GetValue<string>());
            put["description"] = "Descripción " + type;
            Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, put.ToJsonString()));
            put = await ConnectorPutAsync(fixture, seed.Connector);
            Assert.Equal(code, put["configuration"]!["applicationCode"]!.GetValue<string>());

            foreach (var invalid in new JsonNode?[] { JsonValue.Create(new string('X', 129)), null })
            {
                configuration = put["configuration"]!.DeepClone().AsObject();
                configuration["applicationCode"] = invalid;
                Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
                    Patch(put["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = configuration })));
            }
            configuration = put["configuration"]!.DeepClone().AsObject();
            configuration["applicationCode"] = "";
            Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
                Patch(put["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = configuration })));
            Assert.Equal("", (await ConnectorPutAsync(fixture, seed.Connector))["configuration"]!["applicationCode"]!.GetValue<string>());
        }

        var created = new JsonObject
        {
            ["code"] = "CONNECTOR-APPLICATION-CODE", ["name"] = "Conector con código operativo",
            ["technicalConnectionId"] = seed.Connection.ToString("D"), ["status"] = "Active",
            ["readOnlyMode"] = true, ["supportsRemediation"] = false,
            ["operationalConfigurationJson"] = "{\"mode\":\"Production\",\"applicationCode\":\"APP_ALTA\"}"
        };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, "/api/connectors/create", created.ToJsonString()));
        await using var final = fixture.CreateContext();
        var createdEntity = await final.Connectors.SingleAsync(value => value.Code == "CONNECTOR-APPLICATION-CODE");
        Assert.Equal("APP_ALTA", JsonNode.Parse(createdEntity.OperationalConfigurationJson)!["applicationCode"]!.GetValue<string>());
        await AssertCompletedConfigurationJobsAsync(final, 9);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorHttpRejectsForeignFieldsAndPreservesConnectionAndOperations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsOperationalController(Connectors(db), Lifecycle(db));
        });
        var route = $"/api/connectors/{seed.Connector}";
        var put = await ConnectorPutAsync(fixture, seed.Connector);
        await AssertStrictHttpAsync(fixture, route, put);
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var version = put["rowVersion"]!.GetValue<string>();
        foreach (var fields in new JsonObject[] { new() { ["type"] = "SqlServer" }, new() { ["technicalPlatformId"] = Guid.NewGuid() },
                     new() { ["password"] = "ficticia" }, new() { ["configuration"] = new JsonObject { ["host"] = "ajeno" } },
                     new() { ["technicalConnectionId"] = Guid.Empty }, new() { ["technicalConnectionId"] = Guid.NewGuid() } })
            Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, fields)));
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, new() { ["name"] = "Conector editado", ["readOnlyMode"] = false, ["description"] = "" })));
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/update", put.ToJsonString()));
        var editable = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.False(editable["supportsRemediation"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(editable["rowVersion"]!.GetValue<string>(), new() { ["supportsRemediation"] = true })));
        editable = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.True(editable["supportsRemediation"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(editable["rowVersion"]!.GetValue<string>(), new() { ["readOnlyMode"] = true })));
        var readOnly = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.False(readOnly["supportsRemediation"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(readOnly["rowVersion"]!.GetValue<string>(), new() { ["readOnlyMode"] = false })));
        var editableAgain = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.False(editableAgain["supportsRemediation"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(editableAgain["rowVersion"]!.GetValue<string>(), new() { ["supportsRemediation"] = true })));
        var putReadOnly = await ConnectorPutAsync(fixture, seed.Connector);
        putReadOnly["readOnlyMode"] = true;
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, putReadOnly.ToJsonString()));
        var created = new JsonObject
        {
            ["code"] = "CONNECTOR-READ-ONLY",
            ["name"] = "Conector de solo lectura",
            ["technicalConnectionId"] = seed.Connection.ToString("D"),
            ["status"] = "Active",
            ["readOnlyMode"] = true,
            ["supportsRemediation"] = true
        };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, "/api/connectors/create", created.ToJsonString()));
        await using var db = fixture.CreateContext();
        var entity = await db.Connectors.SingleAsync(value => value.PublicId == seed.Connector);
        Assert.Equal("Conector editado", entity.Name); Assert.True(entity.ReadOnlyMode); Assert.False(entity.SupportsRemediation); Assert.Equal("", entity.Description);
        var createdEntity = await db.Connectors.SingleAsync(value => value.Code == "CONNECTOR-READ-ONLY");
        Assert.True(createdEntity.ReadOnlyMode); Assert.False(createdEntity.SupportsRemediation);
        Assert.Equal("{\"mode\":\"Production\"}", entity.OperationalConfigurationJson);
        Assert.Empty(await db.ConnectorOperationConfigurations.ToListAsync());
        var audits = await db.AuditLogs.ToArrayAsync();
        Assert.Equal(7, audits.Count(IsTechnicalConfigurationApplicationAudit));
        Assert.Contains(audits, audit => audit.Action == "Update" && audit.TargetEntityPublicId == createdEntity.PublicId);
        await AssertCompletedConfigurationJobsAsync(db, 1);
        var connection = await db.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        Assert.Equal("{\"host\":\"example.invalid\"}", connection.ConfigurationJson);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CommonOperationsRequireAuthorizationAndCurrentVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsController(null!, null!, ContractOperations(db),
                Lifecycle(db), new CrudService<Connector>(db, PartialUpdateSqlFixture.Audit(db)), null!);
        });
        var route = $"/api/connectors/{seed.Connector}/operationconfigurations";
        JsonObject request;
        await using (var db = fixture.CreateContext()) request = await OperationsPutAsync(db, seed.Connector);
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, request.ToJsonString()));
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var original = request["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, request.ToJsonString()));
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.AuditLogs.ToListAsync());
        var invalid = request.DeepClone().AsObject(); invalid.Remove("operations");
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, invalid.ToJsonString()));
        invalid = request.DeepClone().AsObject(); invalid["operations"]![0]!["executorKind"] = "AD";
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, invalid.ToJsonString()));
        invalid = request.DeepClone().AsObject(); invalid["operations"]![0]!["executionMode"] = "TaskOnly";
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, invalid.ToJsonString()));
        await using (var unchanged = fixture.CreateContext())
        {
            Assert.Empty(await unchanged.ConnectorOperationConfigurations.ToListAsync());
            Assert.Empty(await unchanged.AuditLogs.ToListAsync());
        }
        request["operations"]![0]!["timeoutSeconds"] = 120;
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, request.ToJsonString()));
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, request.ToJsonString()));
        await using var verify = fixture.CreateContext();
        var rows = await verify.ConnectorOperationConfigurations.ToListAsync();
        Assert.Equal(5, rows.Count); Assert.Equal(5, rows.Select(row => row.OperationType).Distinct().Count());
        var permissionRequest = await OperationsPutAsync(verify, seed.Connector);
        Assert.NotEqual(original, permissionRequest["rowVersion"]!.GetValue<string>());
        permissionRequest["operations"]![0]!["maxRetries"] = 0;
        permissionRequest["operations"]![0]!["timeoutSeconds"] = 121;
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, permissionRequest.ToJsonString()));
        verify.ChangeTracker.Clear();
        var roleRows = await verify.ConnectorOperationConfigurations.OrderBy(value => value.OperationType).ToListAsync();
        Assert.Equal(121, roleRows.Single(value => value.OperationType == "Query").TimeoutSeconds);
        Assert.NotEqual(Convert.ToBase64String(rows.Single(value => value.OperationType == "Query").RowVersion),
            Convert.ToBase64String(roleRows.Single(value => value.OperationType == "Query").RowVersion));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedAuditsRollBackMetadataCredentialsAndOperationsAndParameterChangesInvalidateEditors()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var connection = await ConnectionPutAsync(fixture, seed.Connection);
        var connector = await ConnectorPutAsync(fixture, seed.Connector);
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Connections(db, new FailingAudit()).PatchAsync(seed.Connection,
                JsonDocument.Parse(Patch(connection["rowVersion"]!.GetValue<string>(), new() { ["name"] = "No persistir" })).RootElement));
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Connectors(db, new FailingAudit()).PatchAsync(seed.Connector,
                JsonDocument.Parse(Patch(connector["rowVersion"]!.GetValue<string>(), new() { ["name"] = "No persistir" })).RootElement));
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Connections(db, new FailingAudit()).ReplaceCredentialsAsync(seed.Connection,
                new() { RowVersion = Convert.FromBase64String(connection["rowVersion"]!.GetValue<string>()), Values = new() { ["password"] = "ficticia" } }));
        await using (var db = fixture.CreateContext())
        {
            var operations = await OperationsPutAsync(db, seed.Connector); operations["operations"]![0]!["timeoutSeconds"] = 125;
            await ContractOperations(db, new FailingAudit()).ReplaceAsync(seed.Connector, operations.Deserialize<PutConnectorOperationsRequest>(Json)!);
            Assert.Equal(ModelChangeRequestStatuses.Failed, (await db.ModelChangeRequests.AsNoTracking().SingleAsync()).Status);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        }
        Assert.Equal(connection.ToJsonString(), (await ConnectionPutAsync(fixture, seed.Connection)).ToJsonString());
        Assert.Equal(connector.ToJsonString(), (await ConnectorPutAsync(fixture, seed.Connector)).ToJsonString());
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.TechnicalConnectionParameters.ToListAsync()); Assert.Empty(await db.ConnectorOperationConfigurations.ToListAsync());
            var failedAttemptAudit = await db.AuditLogs.SingleAsync();
            Assert.Equal("ApplyModelChange", failedAttemptAudit.Action);
            var entity = await db.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            db.Add(new TechnicalConnectionParameter { TechnicalConnectionId = entity.Id, Key = "password", Value = new SecretProtector().Protect("externa-ficticia"), IsSensitive = true });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Connections(db).PatchAsync(seed.Connection,
                JsonDocument.Parse(Patch(connection["rowVersion"]!.GetValue<string>(), new() { ["name"] = "Viejo" })).RootElement)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TrackedConnectionRejectsStaleNoopAndDoesNotRebaseAnUnrelatedPatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var original = await ConnectionPutAsync(fixture, seed.Connection);
        await using var stale = fixture.CreateContext();
        await stale.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        await using var rebased = fixture.CreateContext();
        await rebased.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        await using (var external = fixture.CreateContext())
        {
            var entity = await external.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            entity.Description = "Descripción guardada por otro editor";
            await external.SaveChangesAsync();
        }
        var current = await ConnectionPutAsync(fixture, seed.Connection);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Connections(stale).UpdateAsync(seed.Connection,
            original.Deserialize<PutTechnicalConnectionRequest>(Json)!)).Status);
        using var patch = JsonDocument.Parse(Patch(current["rowVersion"]!.GetValue<string>(), new() { ["name"] = "Nombre nuevo" }));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Connections(rebased).PatchAsync(seed.Connection, patch.RootElement)).Status);
        Assert.Equal(current.ToJsonString(), (await ConnectionPutAsync(fixture, seed.Connection)).ToJsonString());
        await using var fresh = fixture.CreateContext();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Connections(fresh).PatchAsync(seed.Connection, patch.RootElement)).Status);
        var persisted = await ConnectionPutAsync(fixture, seed.Connection);
        Assert.Equal("Nombre nuevo", persisted["name"]!.GetValue<string>());
        Assert.Equal("Descripción guardada por otro editor", persisted["description"]!.GetValue<string>());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TrackedConnectorRejectsStaleNoopAndDoesNotRebaseAnUnrelatedPatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var original = await ConnectorPutAsync(fixture, seed.Connector);
        await using var stale = fixture.CreateContext();
        await stale.Connectors.SingleAsync(value => value.PublicId == seed.Connector);
        await using var rebased = fixture.CreateContext();
        await rebased.Connectors.SingleAsync(value => value.PublicId == seed.Connector);
        await using (var external = fixture.CreateContext())
        {
            var entity = await external.Connectors.SingleAsync(value => value.PublicId == seed.Connector);
            entity.Description = "Descripción guardada por otro editor";
            await external.SaveChangesAsync();
        }
        var current = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Connectors(stale).UpdateAsync(seed.Connector,
            original.Deserialize<PutConnectorRequest>(Json)!)).Status);
        using var patch = JsonDocument.Parse(Patch(current["rowVersion"]!.GetValue<string>(), new() { ["name"] = "Nombre nuevo" }));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Connectors(rebased).PatchAsync(seed.Connector, patch.RootElement)).Status);
        Assert.Equal(current.ToJsonString(), (await ConnectorPutAsync(fixture, seed.Connector)).ToJsonString());
        await using var fresh = fixture.CreateContext();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Connectors(fresh).PatchAsync(seed.Connector, patch.RootElement)).Status);
        var persisted = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.Equal("Nombre nuevo", persisted["name"]!.GetValue<string>());
        Assert.Equal("Descripción guardada por otro editor", persisted["description"]!.GetValue<string>());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TrackedCredentialOwnerRejectsStaleNoopWithoutLeakingOrReplacingSecrets()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var setup = fixture.CreateContext())
        {
            var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            setup.Add(new TechnicalConnectionParameter { TechnicalConnectionId = connection.Id, Key = "password", IsSensitive = true,
                Value = new SecretProtector().Protect("credencial-ficticia-original") });
            await setup.SaveChangesAsync();
        }
        await using var stale = fixture.CreateContext();
        var tracked = await stale.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        var version = tracked.RowVersion.ToArray();
        await stale.TechnicalConnectionParameters.ToListAsync();
        await using (var external = fixture.CreateContext())
        {
            var parameter = await external.TechnicalConnectionParameters.SingleAsync();
            parameter.Value = new SecretProtector().Protect("credencial-ficticia-nueva");
            await external.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Connections(stale).ReplaceCredentialsAsync(seed.Connection,
            new() { RowVersion = version, Values = new() { ["password"] = "credencial-ficticia-original" } })).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("credencial-ficticia-nueva", new SecretProtector().Unprotect((await verify.TechnicalConnectionParameters.SingleAsync()).Value));
        Assert.Empty(await verify.AuditLogs.ToListAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RefreshingTheConnectionDoesNotMakeTrackedCredentialsCurrent()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var setup = fixture.CreateContext())
        {
            var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            setup.Add(new TechnicalConnectionParameter { TechnicalConnectionId = connection.Id, Key = "password", IsSensitive = true,
                Value = new SecretProtector().Protect("credencial-ficticia-original") });
            await setup.SaveChangesAsync();
        }
        await using var stale = fixture.CreateContext();
        var tracked = await stale.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        await stale.TechnicalConnectionParameters.ToListAsync();
        await using (var external = fixture.CreateContext())
        {
            (await external.TechnicalConnectionParameters.SingleAsync()).Value = new SecretProtector().Protect("credencial-ficticia-nueva");
            await external.SaveChangesAsync();
        }
        await stale.Entry(tracked).ReloadAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Connections(stale).ReplaceCredentialsAsync(seed.Connection,
            new() { RowVersion = tracked.RowVersion, Values = new() { ["password"] = "credencial-ficticia-original" } })).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("credencial-ficticia-nueva", new SecretProtector().Unprotect((await verify.TechnicalConnectionParameters.SingleAsync()).Value));
        Assert.Empty(await verify.AuditLogs.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TrackedOperationOwnerRejectsStaleNoopAfterCommonConfigurationChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var stale = fixture.CreateContext();
        var original = await OperationsPutAsync(stale, seed.Connector);
        await using (var external = fixture.CreateContext())
        {
            var permission = await OperationsPutAsync(external, seed.Connector);
            permission["operations"]![0]!["timeoutSeconds"] = 125;
            Assert.Equal(UseCaseHttpStatus.Ok, (await ContractOperations(external)
                .ReplaceAsync(seed.Connector, permission.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await ContractOperations(stale)
            .ReplaceAsync(seed.Connector, original.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(5, await verify.ConnectorOperationConfigurations.CountAsync());
        Assert.Equal(125, (await verify.ConnectorOperationConfigurations.SingleAsync(value => value.OperationType == "Query")).TimeoutSeconds);
        var actions = await verify.AuditLogs.OrderBy(x => x.Id).Select(x => x.Action).ToArrayAsync();
        Assert.Equal(new[] { "UpdateConnectorOperationConfiguration", "ApplyModelChange" }, actions);
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionConfigurationReplacementPreservesInternalFieldsAndOmittedCredentials()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var setup = fixture.CreateContext())
        {
            var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            connection.ConfigurationJson = "{\"host\":\"example.invalid\",\"baseDn\":\"DC=anterior\",\"internalMarker\":{\"origin\":\"prueba\"}}";
            await setup.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(db, PartialUpdateSqlFixture.Audit(db)), null!, Connections(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/technicalconnections/{seed.Connection}";
        var version = (await ConnectionPutAsync(fixture, seed.Connection))["rowVersion"]!.GetValue<string>();
        var credentials = new JsonObject { ["rowVersion"] = version, ["values"] = new JsonObject {
            ["password"] = "clave-ficticia-inicial", ["bindPassword"] = "bind-ficticio-conservado" } };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials", credentials.ToJsonString()));
        version = (await ConnectionPutAsync(fixture, seed.Connection))["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version,
            new() { ["configuration"] = new JsonObject { ["host"] = "nuevo.invalid", ["port"] = 636, ["useSsl"] = true } })));
        await using (var verify = fixture.CreateContext())
        {
            var connection = await verify.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            var configuration = JsonNode.Parse(connection.ConfigurationJson)!.AsObject();
            Assert.Equal("nuevo.invalid", configuration["host"]!.GetValue<string>());
            // El editor de Conexión ya no administra el DN; conserva el valor que aún puede heredar el Conector.
            Assert.Equal("DC=anterior", configuration["baseDn"]!.GetValue<string>());
            Assert.Equal("prueba", configuration["internalMarker"]!["origin"]!.GetValue<string>());
            var values = await verify.TechnicalConnectionParameters.ToDictionaryAsync(value => value.Key, value => value.Value);
            Assert.Equal("clave-ficticia-inicial", new SecretProtector().Unprotect(values["password"]));
            Assert.Equal("bind-ficticio-conservado", new SecretProtector().Unprotect(values["bindPassword"]));
        }
        version = (await ConnectionPutAsync(fixture, seed.Connection))["rowVersion"]!.GetValue<string>();
        credentials["rowVersion"] = version;
        credentials["values"] = new JsonObject { ["password"] = "clave-ficticia-reemplazada" };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials", credentials.ToJsonString()));
        var beforeInvalid = await ConnectionPutAsync(fixture, seed.Connection);
        credentials["rowVersion"] = beforeInvalid["rowVersion"]!.DeepClone();
        credentials["values"] = new JsonObject { ["password"] = "[CONFIGURED]" };
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials", credentials.ToJsonString()));
        Assert.Equal(beforeInvalid.ToJsonString(), (await ConnectionPutAsync(fixture, seed.Connection)).ToJsonString());
        await using var final = fixture.CreateContext();
        var parameters = await final.TechnicalConnectionParameters.ToDictionaryAsync(value => value.Key, value => value.Value);
        Assert.Equal("clave-ficticia-reemplazada", new SecretProtector().Unprotect(parameters["password"]));
        Assert.Equal("bind-ficticio-conservado", new SecretProtector().Unprotect(parameters["bindPassword"]));
        var audits = await final.AuditLogs.ToListAsync();
        Assert.Equal(3, audits.Count(IsTechnicalConfigurationApplicationAudit));
        var visible = JsonSerializer.Serialize(audits) + JsonSerializer.Serialize(await Connections(final).GetOperationalListAsync(1, 20));
        foreach (var secret in new[] { "clave-ficticia-inicial", "clave-ficticia-reemplazada", "bind-ficticio-conservado" })
            Assert.DoesNotContain(secret, visible);
        await AssertCompletedConfigurationJobsAsync(final, 3);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionTechnologyChangesRequireOwnConfigurationAndRespectHistoricalDependencies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid independentId;
        Guid otherPlatformId;
        await using (var setup = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "OTRA", Name = "Otra plataforma" };
            setup.Add(platform); await setup.SaveChangesAsync(); otherPlatformId = platform.PublicId;
            var original = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            var independent = new TechnicalConnection { Code = "INDEPENDIENTE", Name = "Conexión sin dependencias",
                TechnicalPlatformId = original.TechnicalPlatformId, Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
                ConfigurationJson = "{\"ldapServer\":\"ldap.invalid\",\"baseDn\":\"DC=prueba\",\"internalMarker\":\"conservar\"}" };
            setup.Add(independent); await setup.SaveChangesAsync(); independentId = independent.PublicId;
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(db, PartialUpdateSqlFixture.Audit(db)), null!, Connections(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/technicalconnections/{independentId}";
        var originalPut = await ConnectionPutAsync(fixture, independentId);
        var version = originalPut["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, new() { ["type"] = "SqlServer" })));
        Assert.Equal(originalPut.ToJsonString(), (await ConnectionPutAsync(fixture, independentId)).ToJsonString());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, new() {
            ["type"] = "SqlServer", ["configuration"] = new JsonObject { ["ldapServer"] = null, ["sqlServer"] = "sql.invalid", ["sqlIntegratedSecurity"] = true } })));
        version = (await ConnectionPutAsync(fixture, independentId))["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["technicalPlatformId"] = otherPlatformId })));
        await using (var pending = fixture.CreateContext())
        {
            var destinationId = await pending.TechnicalPlatforms.Where(x => x.PublicId == otherPlatformId).Select(x => x.Id).SingleAsync();
            pending.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead, EntityType = nameof(TechnicalPlatform),
                EntityId = destinationId, Status = ExecutionQueueStatuses.Paused });
            await pending.SaveChangesAsync();
        }
        await using (var applying = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => FinishTechnicalConfigurationAsync(applying));
        Assert.NotEqual(otherPlatformId, (await ConnectionPutAsync(fixture, independentId))["technicalPlatformId"]!.GetValue<Guid>());
        await using (var retry = fixture.CreateContext())
        {
            (await retry.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.ConnectorRead)).Status = ExecutionQueueStatuses.Cancelled;
            (await retry.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle
                && x.Status == ExecutionQueueStatuses.Running)).Status = ExecutionQueueStatuses.Queued;
            await retry.SaveChangesAsync();
            await FinishTechnicalConfigurationAsync(retry);
        }
        var finalPut = await ConnectionPutAsync(fixture, independentId);
        Assert.Equal(otherPlatformId, finalPut["technicalPlatformId"]!.GetValue<Guid>());
        await using (var verify = fixture.CreateContext())
        {
            var entity = await verify.TechnicalConnections.SingleAsync(value => value.PublicId == independentId);
            Assert.Equal(TechnicalConnectionTypes.SqlServer, entity.Type);
            var configuration = JsonNode.Parse(entity.ConfigurationJson)!.AsObject();
            Assert.Equal("sql.invalid", configuration["sqlServer"]!.GetValue<string>());
            Assert.False(configuration.ContainsKey("ldapServer")); Assert.False(configuration.ContainsKey("baseDn"));
            Assert.Equal("conservar", configuration["internalMarker"]!.GetValue<string>());
        }
        var dependentRoute = $"/api/technicalconnections/{seed.Connection}";
        foreach (var historical in new[] { false, true })
        {
            if (historical)
            {
                await using var setup = fixture.CreateContext();
                (await setup.Connectors.SingleAsync(value => value.PublicId == seed.Connector)).IsDeleted = true;
                await setup.SaveChangesAsync();
            }
            var before = await ConnectionPutAsync(fixture, seed.Connection);
            var dependentVersion = before["rowVersion"]!.GetValue<string>();
            Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, dependentRoute, Patch(dependentVersion,
                new() { ["type"] = "SqlServer", ["configuration"] = new JsonObject { ["sqlServer"] = "sql.invalid" } })));
            Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, dependentRoute, Patch(dependentVersion,
                new() { ["technicalPlatformId"] = otherPlatformId })));
            var moved = await ConnectionPutAsync(fixture, seed.Connection);
            Assert.Equal(otherPlatformId, moved["technicalPlatformId"]!.GetValue<Guid>());
            Assert.Equal(before["type"]!.GetValue<string>(), moved["type"]!.GetValue<string>());
        }
        await using var final = fixture.CreateContext();
        Assert.Equal(3, (await final.AuditLogs.ToArrayAsync()).Count(IsTechnicalConfigurationApplicationAudit));
        await AssertCompletedConfigurationJobsAsync(final, 3, cancelledJobs: 1);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorConnectionChangesAreBlockedOnceOperationsExist()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid otherConnectionId;
        await using (var setup = fixture.CreateContext())
        {
            var original = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            var other = new TechnicalConnection { Code = "OTRA", Name = "Otra conexión", TechnicalPlatformId = original.TechnicalPlatformId,
                Type = TechnicalConnectionTypes.ActiveDirectoryLdap, ConfigurationJson = "{\"host\":\"otra.invalid\"}" };
            setup.Add(other); await setup.SaveChangesAsync(); otherConnectionId = other.PublicId;
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsOperationalController(Connectors(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/connectors/{seed.Connector}";
        var originalPut = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.True(HttpStatusCode.OK == await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(originalPut["rowVersion"]!.GetValue<string>(), new() { ["technicalConnectionId"] = otherConnectionId })), fixture.LastResponseBody);
        await using (var setup = fixture.CreateContext())
        {
            var operations = await OperationsPutAsync(setup, seed.Connector);
            operations["operations"]![0]!["timeoutSeconds"] = 125;
            Assert.Equal(UseCaseHttpStatus.Ok, (await ContractOperations(setup)
                .ReplaceAsync(seed.Connector, operations.Deserialize<PutConnectorOperationsRequest>(Json)!)).Status);
        }
        var before = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(before["rowVersion"]!.GetValue<string>(), new() { ["technicalConnectionId"] = seed.Connection })));
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, originalPut.ToJsonString()));
        Assert.Equal(before.ToJsonString(), (await ConnectorPutAsync(fixture, seed.Connector)).ToJsonString());
        Assert.Equal(otherConnectionId, before["technicalConnectionId"]!.GetValue<Guid>());
        await using (var setup = fixture.CreateContext())
        {
            var historicalOperations = await setup.ConnectorOperationConfigurations.ToListAsync();
            Assert.NotEmpty(historicalOperations);
            foreach (var operation in historicalOperations)
            {
                operation.IsDeleted = true;
            }
            await setup.SaveChangesAsync();
        }
        var historicalBefore = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(historicalBefore["rowVersion"]!.GetValue<string>(), new() { ["technicalConnectionId"] = seed.Connection })));
        Assert.Equal(historicalBefore.ToJsonString(), (await ConnectorPutAsync(fixture, seed.Connector)).ToJsonString());
        await using var final = fixture.CreateContext();
        var retainedOperations = await final.ConnectorOperationConfigurations.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(5, retainedOperations.Count);
        Assert.All(retainedOperations, operation => Assert.True(operation.IsDeleted));
        Assert.Equal(2, (await final.AuditLogs.ToArrayAsync()).Count(IsTechnicalConfigurationApplicationAudit));
        await AssertCompletedConfigurationJobsAsync(final, 1);
    }

    private static async Task AssertStrictHttpAsync(PartialUpdateSqlFixture fixture, string route, JsonObject put)
    {
        var version = put["rowVersion"]!.GetValue<string>();
        var noop = Patch(version, new() { ["name"] = put["name"]!.DeepClone() });
        fixture.SetRole(null); Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, noop));
        fixture.SetRole(SysRoleCodes.Auditor); Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Patch, route, noop));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, noop));
        foreach (var changes in new JsonObject[] { new(), new() { ["name"] = null }, new() { ["isDeleted"] = true }, new() { ["rowVersion"] = version } })
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, changes)));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, "{\"changes\":{\"name\":\"X\"}}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, $"{{\"rowVersion\":\"{version}\",\"changes\":{{\"name\":\"X\",\"NAME\":\"Y\"}}}}"));
        var incomplete = put.DeepClone().AsObject(); incomplete.Remove("description");
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, incomplete.ToJsonString()));
        var missing = route[..(route.LastIndexOf('/') + 1)] + Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch, missing, noop));
    }

    private static async Task<(Guid Connection, Guid Connector)> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        var operatorUser = new SysUser { Username = ContractUsername, Email = ContractUsername + "@example.invalid",
            DisplayName = "Operador de contratos del Conector", IsActive = true };
        var administrator = await db.SysRoles.SingleOrDefaultAsync(x => x.Code == SysRoleCodes.SuperAdministrator)
            ?? new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador del escenario", IsActive = true };
        db.Add(operatorUser);
        if (administrator.Id == 0) db.Add(administrator);
        // Las pruebas de aprobación amplían estas políticas sin cambiar la preparación del catálogo.
        foreach (var entity in new[] { nameof(Connector), nameof(TechnicalConnection) })
            foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate }
                         .Concat(entity == nameof(TechnicalConnection) ? [ExecutionOperationTypes.RotateCredentials] : Array.Empty<string>()))
                db.Add(new ActionGovernancePolicy { Code = $"TEST-DIRECT-{entity}-{operation}", Name = "Edición inmediata del contrato", EntityType = entity,
                    OperationType = operation, Status = GovernancePolicyStatuses.Active, ExecutionMode = ActionExecutionModes.Immediate });
        db.Add(new SystemParameter { Key = SATAxis.Application.AccountDiscovery.AccountNamePolicyResolver.GlobalExpressionKey,
            Value = "{{EmployeeNumber}}" });
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONNECTION", Name = "Conexión", Description = "Descripción", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, ConfigurationJson = "{\"host\":\"example.invalid\"}" };
        db.Add(new SysUserRole { SysUserId = operatorUser.Id, SysRoleId = administrator.Id });
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR", Name = "Conector", Description = "Descripción", TechnicalConnectionId = connection.Id,
            ReadOnlyMode = true, SupportsRemediation = false, OperationalConfigurationJson = "{\"mode\":\"Production\"}" };
        db.Add(connector); await db.SaveChangesAsync();
        return (connection.PublicId, connector.PublicId);
    }
    private static async Task<JsonObject> ConnectionPutAsync(PartialUpdateSqlFixture fixture, Guid id)
    {
        await using var db = fixture.CreateContext();
        var value = await db.TechnicalConnections.Include(entity => entity.TechnicalPlatform).SingleAsync(entity => entity.PublicId == id);
        return JsonSerializer.SerializeToNode(new PutTechnicalConnectionRequest { RowVersion = value.RowVersion, Code = value.Code, Name = value.Name,
            Type = value.Type, TechnicalPlatformId = value.TechnicalPlatform!.PublicId, Status = value.Status, Description = value.Description,
            Configuration = TechnicalConnectionUpdateConfiguration.Project(value.Type, value.ConfigurationJson) }, Json)!.AsObject();
    }
    private static async Task<JsonObject> ConnectorPutAsync(PartialUpdateSqlFixture fixture, Guid id)
    {
        await using var db = fixture.CreateContext();
        var value = await db.Connectors.Include(entity => entity.TechnicalConnection).SingleAsync(entity => entity.PublicId == id);
        return JsonSerializer.SerializeToNode(new PutConnectorRequest { RowVersion = value.RowVersion, Code = value.Code, Name = value.Name,
            TechnicalConnectionId = value.TechnicalConnection.PublicId, Status = value.Status, Description = value.Description,
            ReadOnlyMode = value.ReadOnlyMode, SupportsRemediation = value.SupportsRemediation,
            Configuration = new() { Mode = "Production", AccessQuery = "",
                BaseDn = value.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
                    ? ConnectorLdapSearchConfiguration.ResolveBaseDn(value,
                        JsonNode.Parse(value.TechnicalConnection.ConfigurationJson)?["baseDn"]?.GetValue<string>() ?? "") : null,
                UserFilter = value.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
                    ? ConnectorLdapSearchConfiguration.UserFilter : null,
                AccountSource = JsonNode.Parse(value.OperationalConfigurationJson)?["accountSource"]?.GetValue<string>() ?? "Native",
                LookupByNameCommandTemplate = JsonNode.Parse(value.OperationalConfigurationJson)?["lookupByNameCommandTemplate"]?.GetValue<string>() ?? "",
                LookupByExternalIdCommandTemplate = JsonNode.Parse(value.OperationalConfigurationJson)?["lookupByExternalIdCommandTemplate"]?.GetValue<string>() ?? "",
                ApplicationCode = JsonNode.Parse(value.OperationalConfigurationJson)?["applicationCode"]?.GetValue<string>() ?? "" } }, Json)!.AsObject();
    }
    private static async Task<JsonObject> OperationsPutAsync(SataxisDbContext db, Guid id)
    {
        var service = new ConnectorOperationConfigurationService(db, PartialUpdateSqlFixture.Audit(db));
        var operations = await service.GetAsync(id);
        var version = await db.Connectors.Where(value => value.PublicId == id).Select(value => value.RowVersion).SingleAsync();
        return JsonSerializer.SerializeToNode(new PutConnectorOperationsRequest { RowVersion = version,
            Operations = operations.Select(PutConnectorOperationRequest.From).ToArray(), Reason = null }, Json)!.AsObject();
    }
    private static string Patch(string version, JsonObject changes) => new JsonObject { ["rowVersion"] = version, ["changes"] = changes }.ToJsonString();
    private static TechnicalConnectionConsoleApplicationService Connections(SataxisDbContext db, IAuditWriter? audit = null)
        => new(db, new SecretProtector(), audit ?? PartialUpdateSqlFixture.Audit(db), modelTasks: ContractTasks(db, PartialUpdateSqlFixture.Audit(db)));

    private static ConnectorConsoleApplicationService Connectors(SataxisDbContext db, IAuditWriter? audit = null)
        => new(db, null!, new SecretProtector(), audit ?? PartialUpdateSqlFixture.Audit(db), modelTasks: ContractTasks(db, PartialUpdateSqlFixture.Audit(db)));
    private static TechnicalCatalogLifecycleService Lifecycle(SataxisDbContext db) => new(db, PartialUpdateSqlFixture.Audit(db),
        new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));
    private sealed class SecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => value?.StartsWith("protegido:") == true;
        public string Protect(string? value) => "protegido:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value ?? ""));
        public string Unprotect(string? value) => IsProtected(value) ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value![10..])) : value ?? "";
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
