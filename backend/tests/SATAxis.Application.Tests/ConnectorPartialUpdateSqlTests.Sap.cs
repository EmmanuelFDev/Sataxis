using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapConsolePreviewHttpUsesTheSharedReaderAndRecordsSuccessFailureAndCancellation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var setup = fixture.CreateContext())
        {
            var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            connection.Type = "SapRoles";
            connection.ConfigurationJson = JsonSerializer.Serialize(new { host = "inspect", systemNumber = "00", client = "001", language = "ES", username = "TECNICO" });
            setup.TechnicalConnectionParameters.Add(new() { TechnicalConnectionId = connection.Id, Key = "password", IsSensitive = true,
                Value = new SecretProtector().Protect("Clave ficticia ñ con espacios") });
            await setup.SaveChangesAsync();
        }
        ConnectorConsoleApplicationService Console(SataxisDbContext db) => new(db, null!, new SecretProtector(), PartialUpdateSqlFixture.Audit(db),
            capture: new ConnectorCaptureService(db, null!, new SecretProtector(), null!, NullLogger<ConnectorCaptureService>.Instance,
                sapRoles: new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath())));
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsOperationalController(Console(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/connectors/{seed.Connector}/preview";
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, "{\"limit\":1}"));
        var result = JsonSerializer.Deserialize<JsonElement>(fixture.LastResponseBody);
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(1, result.GetProperty("userCount").GetInt32());
        Assert.Single(result.GetProperty("sampleRows").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("groupCount").ValueKind);
        Assert.Contains("Muestra acotada", result.GetProperty("activity").ToString());
        Assert.DoesNotContain("Conexión SQL", result.GetProperty("message").GetString());
        Assert.DoesNotContain("Clave ficticia", fixture.LastResponseBody);
        await using var verify = fixture.CreateContext();
        Assert.Equal(ConnectorRunStatuses.Completed, (await verify.ConnectorRuns.SingleAsync()).Status);
        foreach (var host in new[] { "previewfailure", "wait" })
        {
            var connection = await verify.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            connection.ConfigurationJson = JsonSerializer.Serialize(new { host, systemNumber = "00", client = "001", language = "ES", username = "TECNICO" });
            await verify.SaveChangesAsync();
            if (host == "wait")
            {
                using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Console(verify).PreviewAsync(seed.Connector, null, cancellation.Token));
            }
            else
            {
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, "{\"limit\":2}"));
                var failure = JsonSerializer.Deserialize<JsonElement>(fixture.LastResponseBody);
                Assert.False(failure.GetProperty("success").GetBoolean());
                Assert.Empty(failure.GetProperty("sampleRows").EnumerateArray());
                Assert.DoesNotContain("Clave ficticia", fixture.LastResponseBody);
            }
        }
        var runs = await verify.ConnectorRuns.AsNoTracking().OrderBy(run => run.Id).ToListAsync();
        Assert.Equal(new[] { ConnectorRunStatuses.Completed, ConnectorRunStatuses.Failed, ConnectorRunStatuses.Cancelled }, runs.Select(run => run.Status));
        Assert.All(runs, run => Assert.NotNull(run.FinishedAt));
        Assert.DoesNotContain("Clave ficticia", JsonSerializer.Serialize(runs));
        Assert.Empty(await verify.Accounts.ToListAsync());
        Assert.Empty(await verify.DetectedTechnicalAccesses.ToListAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapPreviewUsesProtectedConnectionAndNeverPersistsPartialObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        foreach (var host in new[] { "inspect", "previewfailure", "wait" })
        {
            await using (var setup = fixture.CreateContext())
            {
                var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
                connection.Type = "SapRoles";
                connection.ConfigurationJson = JsonSerializer.Serialize(new { host, systemNumber = "00", client = "001", language = "ES", username = "TECNICO" });
                if (!await setup.TechnicalConnectionParameters.AnyAsync())
                    setup.TechnicalConnectionParameters.Add(new() { TechnicalConnectionId = connection.Id, Key = "password", IsSensitive = true,
                        Value = new SecretProtector().Protect("Clave ficticia ñ con espacios") });
                await setup.SaveChangesAsync();
            }
            await using var db = fixture.CreateContext();
            var service = new ConnectorCaptureService(db, null!, new SecretProtector(), null!, NullLogger<ConnectorCaptureService>.Instance,
                sapRoles: new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
            if (host == "wait")
            {
                using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.PreviewAsync(seed.Connector, 2, cancellation.Token));
                Assert.Empty(await db.Accounts.ToListAsync());
                Assert.Empty(await db.DetectedTechnicalAccesses.ToListAsync());
                Assert.Empty(await db.ConnectorRuns.ToListAsync());
                Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
                continue;
            }
            var result = await service.PreviewAsync(seed.Connector, 2);
            Assert.Equal(host == "inspect", result.Success);
            Assert.Equal(true, result.Details["sampleOnly"]);
            Assert.Equal(false, result.Details["completeInventory"]);
            Assert.DoesNotContain("Clave ficticia", JsonSerializer.Serialize(result));
            if (result.Success)
            {
                Assert.Equal(2, result.SampleRows.Count);
                Assert.Equal("0", result.SampleRows[0]["RoleCount"]);
                Assert.Contains("indicador de origen: X", result.SampleRows[1]["Roles"]);
            }
            else Assert.Empty(result.SampleRows);
            Assert.Empty(await db.Accounts.ToListAsync());
            Assert.Empty(await db.DetectedTechnicalAccesses.ToListAsync());
            Assert.Empty(await db.ConnectorRuns.ToListAsync());
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapConnectionModesRoundTripWithoutStaleParametersOrCredentialLoss()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var direct = new JsonObject
        {
            ["sapConnectionMode"] = "Direct", ["host"] = "sap.example.invalid", ["systemNumber"] = "00",
            ["client"] = "001", ["language"] = "ES", ["username"] = "TECNICO", ["credentialSource"] = "Manual"
        };
        var balanced = new JsonObject
        {
            ["sapConnectionMode"] = "LoadBalanced", ["sapMessageServer"] = "message.example.invalid",
            ["sapMessageServerService"] = "3600",
            ["sapSystemId"] = "R01", ["sapLogonGroup"] = "PUBLIC", ["client"] = "001", ["language"] = "ES",
            ["username"] = "TECNICO", ["credentialSource"] = "Manual"
        };
        await using (var setup = fixture.CreateContext())
        {
            var connection = await setup.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
            connection.Type = "SapRoles";
            var configuration = direct.DeepClone().AsObject();
            configuration["internalMarker"] = "conservar";
            connection.ConfigurationJson = configuration.ToJsonString();
            await setup.SaveChangesAsync();
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(db, PartialUpdateSqlFixture.Audit(db)),
                null!, Connections(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/technicalconnections/{seed.Connection}";
        const string secret = "clave-ficticia-prueba-modos-sap";
        var put = await ConnectionPutAsync(fixture, seed.Connection);
        var credentials = new JsonObject
        {
            ["rowVersion"] = put["rowVersion"]!.DeepClone(), ["values"] = new JsonObject { ["password"] = secret }
        };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials", credentials.ToJsonString()));
        string protectedValue;
        await using (var db = fixture.CreateContext())
            protectedValue = (await db.TechnicalConnectionParameters.SingleAsync()).Value;
        Assert.DoesNotContain(secret, protectedValue);

        put = await ConnectionPutAsync(fixture, seed.Connection);
        var balancedPatch = balanced.DeepClone().AsObject();
        balancedPatch["host"] = null;
        balancedPatch["systemNumber"] = null;
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(put["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = balancedPatch })));
        Assert.DoesNotContain(secret, fixture.LastResponseBody);
        var afterBalanced = await ConnectionPutAsync(fixture, seed.Connection);
        Assert.True(JsonNode.DeepEquals(balanced, afterBalanced["configuration"]));

        // Una mezcla de modos se rechaza sin modificar configuración, versión ni secreto.
        var mixed = balanced.DeepClone().AsObject();
        mixed["host"] = "otro.example.invalid";
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(afterBalanced["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = mixed })));
        Assert.Equal(afterBalanced.ToJsonString(), (await ConnectionPutAsync(fixture, seed.Connection)).ToJsonString());

        // El regreso por PUT también debe eliminar todos los parámetros del otro modo.
        afterBalanced["configuration"] = direct.DeepClone();
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, afterBalanced.ToJsonString()));
        Assert.DoesNotContain(secret, fixture.LastResponseBody);
        Assert.True(JsonNode.DeepEquals(direct, (await ConnectionPutAsync(fixture, seed.Connection))["configuration"]));
        await using var verify = fixture.CreateContext();
        var finalConnection = await verify.TechnicalConnections.SingleAsync(value => value.PublicId == seed.Connection);
        Assert.Equal("conservar", JsonNode.Parse(finalConnection.ConfigurationJson)!["internalMarker"]!.GetValue<string>());
        Assert.Equal(finalConnection.Id, (await verify.Connectors.SingleAsync(value => value.PublicId == seed.Connector)).TechnicalConnectionId);
        var parameter = await verify.TechnicalConnectionParameters.SingleAsync();
        Assert.Equal(protectedValue, parameter.Value);
        Assert.Equal(secret, new SecretProtector().Unprotect(parameter.Value));
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(await verify.AuditLogs.ToListAsync()));
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(await Connections(verify).GetOperationalListAsync(1, 20)));
        await AssertCompletedConfigurationJobsAsync(verify, 3);
    }
}
