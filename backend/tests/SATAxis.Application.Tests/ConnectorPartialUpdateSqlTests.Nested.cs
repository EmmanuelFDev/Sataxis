using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectionNestedPatchPreservesStoredOptionsAndExplicitRemovalIsVersioned()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
            entity.ConfigurationJson = """{"ldapServer":"ldap.invalid","domainDns":"example.invalid","timeoutSeconds":20,"useSsl":true,"internalMarker":"conservar"}""";
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(db, PartialUpdateSqlFixture.Audit(db)), null!, Connections(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/technicalconnections/{seed.Connection}";
        var before = await ConnectionPutAsync(fixture, seed.Connection);
        var staleVersion = before["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(staleVersion, new() { ["configuration"] = new JsonObject { ["timeoutSeconds"] = 30 } })));
        var after = await ConnectionPutAsync(fixture, seed.Connection);
        Assert.Equal("ldap.invalid", after["configuration"]!["ldapServer"]!.GetValue<string>());
        Assert.Equal("example.invalid", after["configuration"]!["domainDns"]!.GetValue<string>());
        Assert.True(after["configuration"]!["useSsl"]!.GetValue<bool>());
        Assert.Equal(30, after["configuration"]!["timeoutSeconds"]!.GetValue<int>());
        var version = after["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(version, new() { ["configuration"] = new JsonObject { ["internalMarker"] = null } })));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(version, new() { ["configuration"] = new JsonObject { ["sqlServer"] = null } })));
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(staleVersion, new() { ["configuration"] = new JsonObject { ["domainDns"] = null } })));
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(version, new() { ["configuration"] = new JsonObject { ["domainDns"] = null } })));
        await using var verify = fixture.CreateContext();
        var stored = JsonNode.Parse((await verify.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection)).ConfigurationJson)!;
        Assert.Null(stored["domainDns"]);
        Assert.Equal("ldap.invalid", stored["ldapServer"]!.GetValue<string>());
        Assert.Equal("conservar", stored["internalMarker"]!.GetValue<string>());
        await AssertCompletedConfigurationJobsAsync(verify, 2);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorNestedPatchPreservesStoredQueriesApplicationAndNamingPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            entity.OperationalConfigurationJson = """{"mode":"Production","applicationCode":"APP","accessQuery":"consulta","scopedAccessQuery":"acotada","accountNamePolicyMode":"Disabled","accountNamePolicyCaseSensitive":true,"internalMarker":"conservar"}""";
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new ConnectorsOperationalController(Connectors(provider.GetRequiredService<SataxisDbContext>()),
            Lifecycle(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/connectors/{seed.Connector}";
        var before = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(before["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = new JsonObject { ["mode"] = "QA" } })));
        await using (var db = fixture.CreateContext())
        {
            var stored = JsonNode.Parse((await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).OperationalConfigurationJson)!;
            Assert.Equal("QA", stored["mode"]!.GetValue<string>());
            Assert.Equal("APP", stored["applicationCode"]!.GetValue<string>());
            Assert.Equal("consulta", stored["accessQuery"]!.GetValue<string>());
            Assert.Equal("acotada", stored["scopedAccessQuery"]!.GetValue<string>());
            Assert.Equal("Disabled", stored["accountNamePolicyMode"]!.GetValue<string>());
            Assert.True(stored["accountNamePolicyCaseSensitive"]!.GetValue<bool>());
            Assert.Equal("conservar", stored["internalMarker"]!.GetValue<string>());
        }
        var after = await ConnectorPutAsync(fixture, seed.Connector);
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(after["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = new JsonObject { ["applicationCode"] = "" } })));
        await using var verify = fixture.CreateContext();
        var final = JsonNode.Parse((await verify.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).OperationalConfigurationJson)!;
        Assert.Equal("", final["applicationCode"]!.GetValue<string>());
        Assert.Equal("acotada", final["scopedAccessQuery"]!.GetValue<string>());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorPatchIgnoresMechanismAndOperationOrder()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Grupos A", Kind = "AdGroupMembership",
            Operations = [new() { OperationType = "Query" }, new() { OperationType = "Verify" }] };
        var second = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Grupos B", Kind = "AdGroupMembership" };
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            entity.OperationalConfigurationJson = JsonSerializer.Serialize(new
            {
                mode = "Production", accountNamePolicyMode = "Disabled", mechanisms = new[] { first, second }
            }, Json);
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new ConnectorsOperationalController(Connectors(provider.GetRequiredService<SataxisDbContext>()),
            Lifecycle(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/connectors/{seed.Connector}";
        var before = await ConnectorPutAsync(fixture, seed.Connector);
        var version = before["rowVersion"]!.GetValue<string>();
        static JsonObject Changes(params ConnectorAccessMechanismConfiguration[] mechanisms) =>
            new() { ["configuration"] = new JsonObject { ["mechanisms"] = JsonSerializer.SerializeToNode(mechanisms, Json) } };
        var permuted = first with { Operations = first.Operations.Reverse().ToArray() };
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, Changes(second, permuted))));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route, Patch(version, Changes(first, first))));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(version, Changes(first with { Operations = [first.Operations[0], first.Operations[0]] }, second))));
        Assert.Equal(version, (await ConnectorPutAsync(fixture, seed.Connector))["rowVersion"]!.GetValue<string>());
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(version, Changes(second, permuted with { Name = "Grupos editados" }))));
        await using var verify = fixture.CreateContext();
        var saved = await verify.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
        Assert.Contains("Grupos editados", saved.OperationalConfigurationJson);
        Assert.NotEqual(version, Convert.ToBase64String(saved.RowVersion));
    }
}
