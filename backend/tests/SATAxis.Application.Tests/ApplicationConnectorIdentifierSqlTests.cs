using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ApplicationConnectorIdentifierSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static ConnectorAccessMechanismConfiguration Table() => new() {
        Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable", Schema = "dbo", Table = "Accesos",
        AccountColumn = "UserID", AccessColumn = "RolID", ApplicationColumn = "SisID", ApplicationIdentifierType = "Int32" };

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationPersistsWithConcurrencyAndCannotChangeWithInactiveAccesses()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "SQL", Name = "SQL", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { Table() } }, Json) };
        var application = new BusinessApplication { Code = "APP-ALFANUMERICA", Name = "Aplicación" };
        db.AddRange(connector, application); await db.SaveChangesAsync();
        var link = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        db.Add(link); await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new BusinessApplicationManagementService(db, audit,
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit), new AccessImpactPopulationQuery(db));
        var version = Convert.ToBase64String(link.RowVersion);
        await service.ConfigureConnectorAsync(application.PublicId, new(connector.PublicId, "00012", version), false);
        var response = Assert.Single((await service.GetConnectorsAsync(application.PublicId))!);
        Assert.Equal("12", response.ExternalApplicationIdentifier);
        Assert.False(response.HasTechnicalAccesses);
        Assert.NotEqual(version, Convert.ToBase64String(response.ConfigurationRowVersion));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.ConfigureConnectorAsync(application.PublicId,
            new(connector.PublicId, "13", version), false));
        db.ChangeTracker.Clear();
        db.Add(new TechnicalRole { Code = "ROL", Name = "Rol inactivo", Status = "Inactive",
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement });
        await db.SaveChangesAsync();
        response = Assert.Single((await service.GetConnectorsAsync(application.PublicId))!);
        Assert.True(response.HasTechnicalAccesses);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConfigureConnectorAsync(application.PublicId,
            new(connector.PublicId, "13", Convert.ToBase64String(response.ConfigurationRowVersion)), false));
        Assert.Contains("Roles o Permisos Técnicos", error.Message);
        Assert.Equal("12", await db.BusinessApplicationConnectors.Select(x => x.ExternalApplicationIdentifier).SingleAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedDefinitionSavesConfigurationBeforeAccessesAndRollsBackInvalidChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" }; db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var mechanism = Table();
        var connector = new Connector { Code = "SQL", Name = "SQL", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "SqlTable", mechanisms = new[] { mechanism } }, Json) };
        db.Add(connector); await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit);
        var population = new AccessImpactPopulationQuery(db);
        var applications = new BusinessApplicationManagementService(db, audit, tasks, population);
        var models = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit, tasks, population);
        var definitions = new BusinessApplicationDefinitionService(db, applications, models, new TechnicalCatalogLifecycleService(db, audit, tasks, population));
        SaveBusinessApplicationDefinitionRequest Request(string code, string externalId)
        {
            var permission = new SaveTechnicalPermissionModelRequest("ROL-COMUN", "Permiso", Guid.Empty, connector.PublicId, null,
                new() { Code = "", ResourceType = "Object", ExternalReference = "MISMO-ROL", ExternalReferenceType = "SqlEntitlementTable" },
                "SqlEntitlementTable", "", "Medium", "Active",
                Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type =>
                    new TechnicalPermissionOperationModel(null, type, "InheritConnector", null, null, null, null, "Active")).ToArray())
                { AccessMechanismId = mechanism.Id };
            return new(new(code, code, "", "Medium", null, null, "Active", "OnDemand", [], [connector.PublicId]), null,
                [new(Guid.NewGuid(), null, "Save", permission, null)], [], "Prueba de configuración",
                ConnectorConfigurations: [new(connector.PublicId, externalId, null)]);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => definitions.SaveAsync(null, Request("INVALIDA", "APP")));
        Assert.Empty(await db.BusinessApplications.ToArrayAsync());
        Assert.Empty(await db.BusinessApplicationConnectors.ToArrayAsync());
        Assert.Empty(await db.AuditLogs.ToArrayAsync());
        var first = await SaveAndApplyAsync(Request("APP-UNO", "12"));
        await SaveAndApplyAsync(Request("APP-DOS", "13"));
        var resources = await db.TechnicalAccessResources.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, resources.Length);
        Assert.NotEqual(resources[0].ExternalScope, resources[1].ExternalScope);
        Assert.Single(await models.GetEligibleResourcesAsync(connector.PublicId, first.Application.PublicId, "SqlEntitlementTable"));
        var link = Assert.Single((await applications.GetConnectorsAsync(first.Application.PublicId))!);
        var saved = await applications.GetAsync(first.Application.PublicId);
        var edit = new SaveBusinessApplicationDefinitionRequest(new("APP-UNO", "Cambio que debe revertirse", "", "Medium", null, null, "Active", "OnDemand", [], null),
            Convert.ToBase64String(saved!.RowVersion), [], [], null,
            ConnectorConfigurations: [new(connector.PublicId, "14", Convert.ToBase64String(link.ConfigurationRowVersion))]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => definitions.SaveAsync(first.Application.PublicId, edit));
        db.ChangeTracker.Clear();
        Assert.Equal("APP-UNO", (await applications.GetAsync(first.Application.PublicId))!.Name);
        Assert.Equal("12", Assert.Single((await applications.GetConnectorsAsync(first.Application.PublicId))!).ExternalApplicationIdentifier);

        async Task<BusinessApplicationDefinitionSaveResult> SaveAndApplyAsync(SaveBusinessApplicationDefinitionRequest request)
        {
            var result = await definitions.SaveAsync(null, request);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Application.ModelChangeTaskId);
            Assert.Empty(await db.TechnicalPermissions.Where(x => x.BusinessApplicationId == result.Application.Id).ToArrayAsync());
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var worker = new BusinessApplicationManagementService(db, audit,
                new AccessChangeTaskApplicationService(db, new SATAxis.Worker.WorkerCurrentSysUserService()), population);
            await worker.PrepareModelPopulationAsync(task.Id);
            await new SoDActivationGuard(db).ExecuteAsync(task.Id, ct => worker.ApplyDefinitionModelAsync(task.Id, ct));
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            return result;
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GrantQueryRevokeAndInventoryKeepTwoSisIdsSeparate()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.Usuarios(Id int NOT NULL, UserName nvarchar(128) NOT NULL); CREATE TABLE dbo.Accesos(UserID nvarchar(128) NOT NULL, RolID nvarchar(128) NOT NULL, SisID int NOT NULL); INSERT dbo.Usuarios VALUES(1,N'usuario');");
        var mechanism = Table();
        var statements = SqlEntitlementTableCommands.Build(mechanism);
        await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
        async Task<object?> Execute(string sql, string sisId, bool scalar = false)
        {
            await using var command = new SqlCommand(sql, connection);
            AccessImpactService.AddSqlParameters(command, new Dictionary<string, string> {
                ["externalApplicationIdentifier"] = sisId, ["applicationIdentifierType"] = "Int32",
                ["resourceExternalReference"] = "MISMO-ROL", ["resolvedAccountName"] = "usuario" }, "usuario", "MISMO-ROL", "APP-ALFANUMERICA");
            return scalar ? await command.ExecuteScalarAsync() : await command.ExecuteNonQueryAsync();
        }
        await Execute(statements.Grant, "12"); await Execute(statements.Grant, "13"); await Execute(statements.Grant, "12");
        Assert.True((bool)(await Execute(statements.Query, "12", true))!);
        var config = new { connectionString = db.Database.GetConnectionString(), accountSource = "SqlTable",
            accountTableSchema = "dbo", accountTable = "Usuarios", accountIdColumn = "Id", accountNameColumn = "UserName", mechanisms = new[] { mechanism } };
        var read = new ExternalSqlReadService();
        var observations = await read.ReadAccessesAsync(JsonSerializer.Serialize(config, Json));
        Assert.Equal(2, observations.Count);
        Assert.Equal(new[] { "12", "13" }, observations.Select(x => x.ApplicationCode).Order().ToArray());
        Assert.Equal(2, observations.Select(x => x.ExternalScope).Distinct().Count());
        Assert.All(observations, row => Assert.Equal(SqlTableApplicationIdentifier.Scope(mechanism, row.ApplicationCode), row.ExternalScope));
        await Execute(statements.Revoke, "12");
        Assert.False((bool)(await Execute(statements.Query, "12", true))!);
        Assert.True((bool)(await Execute(statements.Query, "13", true))!);
        var scoped = await read.ReadAccessesForExternalAccountIdsAsync(JsonSerializer.Serialize(config, Json), ["1"]);
        Assert.Equal("13", Assert.Single(scoped).ApplicationCode);
        var invalid = mechanism with { AccessQuery = "SELECT UserName, CONVERT(nvarchar(512),Id) AS ExternalAccountId, N'ROL' AS AccessCode FROM dbo.Usuarios WHERE 1=0",
            ScopedAccessQuery = "SELECT UserName, CONVERT(nvarchar(512),Id) AS ExternalAccountId, N'ROL' AS AccessCode FROM dbo.Usuarios WHERE CONVERT(nvarchar(512),Id) IN ({{SATAxisExternalAccountIdParameters}})" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => read.ReadAccessesAsync(JsonSerializer.Serialize(
            new { config.connectionString, config.accountSource, mechanisms = new[] { invalid } }, Json)));
    }
}
