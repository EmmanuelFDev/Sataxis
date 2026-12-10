using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ConnectorAccountPolicySqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CreateRejectsAbsentBlankOrDeletedGlobalPolicyButAllowsExplicitAlternatives()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Guid connectionId;
        await using (var db = fixture.CreateContext())
        {
            db.Add(new ActionGovernancePolicy { Code = "TEST-CONNECTOR-CREATE-DIRECT", Name = "Alta inmediata para validar nombres",
                EntityType = nameof(Connector), OperationType = ExecutionOperationTypes.Create,
                Status = GovernancePolicyStatuses.Active, ExecutionMode = ActionExecutionModes.Immediate });
            var platform = new TechnicalPlatform { Code = "POLICY", Name = "Políticas" };
            db.Add(platform); await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "POLICY", Name = "Políticas", Type = "ActiveDirectoryLdap", TechnicalPlatformId = platform.Id };
            db.Add(connection); await db.SaveChangesAsync(); connectionId = connection.PublicId;
        }

        foreach (var state in new[] { "Absent", "Blank", "Deleted" })
        {
            await using (var db = fixture.CreateContext())
            {
                var parameter = await db.SystemParameters.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Key == AccountNamePolicyResolver.GlobalExpressionKey);
                if (state != "Absent")
                {
                    if (parameter is null) db.Add(parameter = new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey });
                    parameter.Value = state == "Blank" ? "   " : "{{EmployeeNumber}}";
                    parameter.IsDeleted = state == "Deleted";
                    await db.SaveChangesAsync();
                }
                var response = await Service(db).CreateAsync(CreatePayload(connectionId, "GLOBAL-" + state, "Global"));
                AssertMissingGlobal(response);
            }
            await using var verify = fixture.CreateContext();
            Assert.Empty(await verify.Connectors.ToListAsync());
        }

        foreach (var mode in new[] { "Disabled", "Custom" })
        {
            await using var db = fixture.CreateContext();
            var response = await Service(db).CreateAsync(CreatePayload(connectionId, mode, mode));
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        }
        await using (var db = fixture.CreateContext())
        {
            // Una definición nueva, sin restaurar el parámetro eliminado.
            db.Add(new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "{{EmployeeNumber}}" });
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).CreateAsync(CreatePayload(connectionId, "GLOBAL-OK", "Global"))).Status);
        }
        await using var final = fixture.CreateContext();
        Assert.Equal(3, await final.Connectors.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PutAndPatchRevalidateUnchangedGlobalModeAndDoNotPersistRejectedChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Guid connectorId;
        await using (var db = fixture.CreateContext())
        {
            db.Add(new ActionGovernancePolicy { Code = "TEST-CONNECTOR-EDIT-DIRECT", Name = "Edición inmediata para validar nombres",
                EntityType = nameof(Connector), OperationType = ExecutionOperationTypes.UpdateAttributes,
                Status = GovernancePolicyStatuses.Active, ExecutionMode = ActionExecutionModes.Immediate });
            var platform = new TechnicalPlatform { Code = "POLICY", Name = "Políticas" };
            db.Add(platform); await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "POLICY", Name = "Políticas", Type = "ActiveDirectoryLdap", TechnicalPlatformId = platform.Id };
            db.Add(connection); await db.SaveChangesAsync();
            var connector = new Connector { Code = "POLICY", Name = "Original", TechnicalConnectionId = connection.Id,
                OperationalConfigurationJson = "{\"accountNamePolicyMode\":\"Global\"}" };
            db.Add(connector); await db.SaveChangesAsync(); connectorId = connector.PublicId;
        }
        foreach (var patch in new[] { false, true })
        {
            await using var db = fixture.CreateContext();
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.PublicId == connectorId);
            var response = patch
                ? await Service(db).PatchAsync(connectorId, JsonSerializer.SerializeToElement(new { rowVersion = connector.RowVersion, changes = new { name = "Rechazado" } }, Json))
                : await Service(db).UpdateAsync(connectorId, new PutConnectorRequest { RowVersion = connector.RowVersion, Code = connector.Code,
                    Name = "Rechazado", TechnicalConnectionId = connector.TechnicalConnection.PublicId, Status = connector.Status,
                    Description = connector.Description, ReadOnlyMode = connector.ReadOnlyMode, SupportsRemediation = connector.SupportsRemediation,
                    Configuration = new() { AccountNamePolicyMode = "Global" } });
            AssertMissingGlobal(response);
            await using var verification = fixture.CreateContext();
            var persisted = await verification.Connectors.SingleAsync(x => x.PublicId == connectorId);
            Assert.Equal("Original", persisted.Name);
            Assert.Equal(connector.RowVersion, persisted.RowVersion);
            Assert.Empty(await verification.AuditLogs.ToListAsync());
        }
        await using (var db = fixture.CreateContext())
        {
            db.Add(new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "{{EmployeeNumber}}" });
            await db.SaveChangesAsync();
            var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).PatchAsync(connectorId, JsonSerializer.SerializeToElement(new {
                rowVersion = connector.RowVersion, changes = new { name = "Aceptado" } }, Json))).Status);
        }
        await using var final = fixture.CreateContext();
        Assert.Equal("Aceptado", (await final.Connectors.SingleAsync(x => x.PublicId == connectorId)).Name);
        Assert.Single(await final.AuditLogs.ToListAsync());
    }

    private static JsonElement CreatePayload(Guid connectionId, string code, string mode) => JsonSerializer.SerializeToElement(new {
        code, name = code, technicalConnectionId = connectionId, status = "Active",
        operationalConfigurationJson = JsonSerializer.Serialize(new { accountNamePolicyMode = mode,
            accountNamePolicyExpression = "{{left(firstname,1)}}{{LASTNAME}}" }, Json)
    }, Json);

    private static void AssertMissingGlobal(UseCaseResponse response)
    {
        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        var message = JsonSerializer.SerializeToElement(response.Value).GetProperty("message").GetString();
        Assert.Equal("La política global de nombres de cuenta no está definida.", message);
        Assert.DoesNotContain("Configuración", message);
    }

    // Estas pruebas no necesitan leer secretos ni sistemas externos.
    private static ConnectorConsoleApplicationService Service(SataxisDbContext db) => new(db, null!, null!, PartialUpdateSqlFixture.Audit(db),
        new SATAxis.Infrastructure.AccountDiscovery.AccountNamePolicyValidator(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location));
}
