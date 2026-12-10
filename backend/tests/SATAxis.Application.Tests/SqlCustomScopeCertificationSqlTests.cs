using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlCustomScopeCertificationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationCaptureSeparatesScopeAndNeverRetiresAccessAfterInvalidInventory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long accountId, appId, platformId, connectorId;
        Dictionary<string, long> permissionIds;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.ScopeAccounts(Id int PRIMARY KEY,UserName nvarchar(128)); INSERT dbo.ScopeAccounts VALUES(42,N'cuenta'); CREATE TABLE dbo.ScopeAccess(AccountId int,Codigo nvarchar(128),Ambito nvarchar(256)); INSERT dbo.ScopeAccess VALUES(42,N'VENTAS',N'A'),(42,N'VENTAS',N'B'),(42,N'VENTAS',NULL);");
            var platform = new TechnicalPlatform { Code = "SCOPE", Name = "SQL" };
            var app = new BusinessApplication { Code = "APP", Name = "Aplicación" };
            var person = new Person { EmployeeNumber = "SCOPE", FirstName = "Persona", LastName = "Prueba" };
            db.AddRange(platform, app, person); await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id,
                ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() }) };
            db.Add(connection); await db.SaveChangesAsync();
            var inventory = "SELECT u.UserName,CONVERT(nvarchar(512),u.Id) AS ExternalAccountId,a.Codigo AS AccessCode,a.Ambito AS ExternalScope FROM dbo.ScopeAccounts u JOIN dbo.ScopeAccess a ON a.AccountId=u.Id";
            var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Ámbitos", Kind = "SqlCustomCommand",
                AccessQuery = inventory, ScopedAccessQuery = inventory + " WHERE CONVERT(nvarchar(512),u.Id) IN ({{SATAxisExternalAccountIdParameters}})" };
            var connector = new Connector { Code = "SQL", Name = "SQL", TechnicalConnectionId = connection.Id,
                OperationalConfigurationJson = Config(mechanism) };
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta", NormalizedUsername = "CUENTA" };
            db.AddRange(connector, account); await db.SaveChangesAsync();
            var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
            db.Add(applicationConnector); await db.SaveChangesAsync();
            permissionIds = new();
            foreach (var scope in new[] { "A", "B", "" })
            {
                var resource = new TechnicalAccessResource { Code = "RES-" + scope, TechnicalConnectionId = connection.Id, BusinessApplicationId = app.Id,
                    ExternalReference = "VENTAS", ExternalReferenceType = "SqlCustomCommand", ExternalScope = scope, ResourceType = "Object" };
                db.Add(resource); await db.SaveChangesAsync();
                var permission = new TechnicalPermission { Code = "PERM-" + scope, Name = "Ventas " + scope, BusinessApplicationId = app.Id,
                    ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = "SqlCustomCommand", TechnicalAccessResourceId = resource.Id };
                db.Add(permission); await db.SaveChangesAsync(); permissionIds[scope] = permission.Id;
            }
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new PlainSecretProtector());
            Assert.NotNull(await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, app.Id, default));
            var relation = await db.AccountTechnicalConnections.SingleAsync(value => value.AccountId == account.Id && value.ConnectorId == connector.Id);
            db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = applicationConnector.Id,
                AccountTechnicalConnectionId = relation.Id }); await db.SaveChangesAsync();
            accountId = account.Id; appId = app.Id; platformId = platform.Id; connectorId = connector.Id;
        }
        var first = await CaptureAsync(); Assert.True(first.Succeeded, string.Join("; ", first.Errors));
        Assert.True(Assert.Single(first.Sources).AbsenceEvidenceComplete);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(3, await db.AccountTechnicalPermissionAssignments.CountAsync(value => value.AccountId == accountId && value.ObservedState == "Present"));
            await db.Database.ExecuteSqlRawAsync("DELETE dbo.ScopeAccess WHERE Ambito=N'B'");
        }
        var second = await CaptureAsync(); Assert.True(second.Succeeded, string.Join("; ", second.Errors));
        Assert.True(Assert.Single(second.Sources).AbsenceEvidenceComplete);
        await using (var db = fixture.CreateContext())
        {
            var assignments = await db.AccountTechnicalPermissionAssignments.Where(value => value.AccountId == accountId).ToDictionaryAsync(value => value.TechnicalPermissionId);
            Assert.Equal("Present", assignments[permissionIds["A"]].ObservedState);
            Assert.Equal("Present", assignments[permissionIds[""]].ObservedState);
            Assert.Equal("Absent", assignments[permissionIds["B"]].ObservedState);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            var connector = await db.Connectors.SingleAsync(value => value.Id == connectorId);
            connector.OperationalConfigurationJson = connector.OperationalConfigurationJson.Replace(",a.Ambito AS ExternalScope", "");
            await db.SaveChangesAsync();
        }
        var failed = await CaptureAsync(); Assert.False(failed.Succeeded);
        Assert.NotEqual(true, Assert.Single(failed.Sources).AbsenceEvidenceComplete);
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.AccountTechnicalPermissionAssignments.CountAsync(value => value.AccountId == accountId && value.ObservedState == "Present"));
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());

        async Task<CertificationEvidencePreparationResult> CaptureAsync()
        {
            await using var db = fixture.CreateContext(); var secrets = new PlainSecretProtector(); var audit = PartialUpdateSqlFixture.Audit(db);
            var service = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit, NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            return await service.PrepareCertificationEvidenceAsync(CertificationScope.All with {
                AccountIds = new HashSet<long> { accountId }, BusinessApplicationIds = new HashSet<long> { appId },
                TechnicalPlatformIds = new HashSet<long> { platformId } }, populationResolved: true);
        }
        static string Config(ConnectorAccessMechanismConfiguration mechanism) => JsonSerializer.Serialize(new {
            accountSource = "SqlTable", accountTable = "ScopeAccounts", accountIdColumn = "Id", accountNameColumn = "UserName", mechanisms = new[] { mechanism }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private sealed class PlainSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? value) => value ?? "";
        public string Unprotect(string? value) => value ?? "";
    }
}
