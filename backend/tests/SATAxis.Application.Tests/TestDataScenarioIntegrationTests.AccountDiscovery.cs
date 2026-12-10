using SATAxis.Application.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task AssertScenarioAccountPoliciesAsync(TestFixture fixture)
    {
        fixture.Db.ChangeTracker.Clear();
        var connectors = await fixture.Db.Connectors.AsNoTracking().ToListAsync();
        var accounts = await fixture.Db.Accounts.AsNoTracking().Include(x => x.TechnicalPlatform).ToListAsync();
        Assert.All(accounts, account =>
        {
            Assert.EndsWith("_pr1", account.Username, StringComparison.OrdinalIgnoreCase);
            // Cambiar el nombre de ingreso no crea una identidad distinta en una recarga.
            if (account.Source != "Manual SATAxis")
                Assert.Equal(TestDataPublicIds.For<Account>(account.TechnicalPlatform!.Code,
                    account.Username[..^4]), account.PublicId);
        });
        var policies = new Dictionary<string, (string Expression, string Account)>
        {
            ["AD_NOVA"] = ("{{MainAccountName}}", "jperez02_pr1"),
            ["SQL_SAT_CONTROL_STAGE"] = (@"nova\{{MainAccountName}}", @"nova\jperez02_pr1"),
            ["SQL_SW_SECURITY"] = ("{{MainAccountName}}", "jperez02_pr1"),
            [TestDataScenarioPolicy.Prefix + "CONN-COMM-SQL"] = ("{{Left(FirstName, 1)}}{{LastName}}sql_pr1", "jperezsql_pr1")
        };
        foreach (var (code, expected) in policies)
        {
            var connector = Assert.Single(connectors, x => x.Code == code);
            using var json = JsonDocument.Parse(connector.OperationalConfigurationJson);
            var configuration = json.RootElement;
            Assert.Equal("Custom", configuration.GetProperty("accountNamePolicyMode").GetString());
            var expression = configuration.GetProperty("accountNamePolicyExpression").GetString()!;
            Assert.Equal(expected.Expression, expression);
            Assert.False(configuration.GetProperty("accountNamePolicyCaseSensitive").GetBoolean());
            var pattern = AccountNamePolicyTemplate.Parse(new(expression)).Bind(new Dictionary<string, string?> {
                ["FirstName"] = "Juan", ["LastName"] = "Perez", ["MainAccountName"] = "jperez02_pr1" });
            Assert.True(new AccountNamePatternMatcher(pattern, TimeSpan.FromMilliseconds(100)).IsMatch(expected.Account));
            if (code.EndsWith("CONN-COMM-SQL", StringComparison.Ordinal))
            {
                Assert.False(configuration.TryGetProperty("externalAccountIdType", out _));
                Assert.Equal("SELECT DISTINCT UserName AS ExternalAccountId, UserName AS AccountName FROM seguridad.AccesosUsuarios;",
                    configuration.GetProperty("accountEnumerationQuery").GetString());
                foreach (var lookup in new[] { "lookupByNameCommandTemplate", "lookupByExternalIdCommandTemplate" })
                {
                    var query = configuration.GetProperty(lookup).GetString()!;
                    Assert.Contains("UserName AS ExternalAccountId", query, StringComparison.Ordinal);
                    Assert.DoesNotContain("ExternalAccountIdType", query, StringComparison.Ordinal);
                    Assert.DoesNotContain("ExternalAccountStatus", query, StringComparison.Ordinal);
                }
                Assert.False(configuration.TryGetProperty("accessQuery", out _));
                Assert.False(configuration.TryGetProperty("scopedAccessQuery", out _));
                var mechanism = Assert.Single(configuration.GetProperty("mechanisms").EnumerateArray().ToArray());
                foreach (var queryName in new[] { "accessQuery", "scopedAccessQuery" })
                {
                    var query = mechanism.GetProperty(queryName).GetString()!;
                    Assert.DoesNotContain("EmployeeNumber", query, StringComparison.Ordinal);
                    Assert.Contains("FROM seguridad.AccesosUsuarios", query, StringComparison.Ordinal);
                    Assert.Contains("UserName AS ExternalAccountId", query, StringComparison.Ordinal);
                    Assert.Contains("PermissionCode AS AccessCode", query, StringComparison.Ordinal);
                }
            }
        }
    }

    // Historia sintética exclusivamente para probar FKs y retiro; no representa una lectura de AD.
    private static async Task AddDiscoveryHistoryForRemovalAsync(TestFixture fixture)
    {
        var db = fixture.Db;
        var campaign = await CreateCertificationCampaignForTestAsync(fixture);
        var person = await db.Persons.FirstAsync();
        var connector = await db.Connectors.FirstAsync();
        var actor = await db.SysUsers.FirstAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "PRUEBA-RETIRO-" + Guid.NewGuid().ToString("N") };
        db.Add(run); await db.SaveChangesAsync();
        var execution = new AccountDiscoveryExecution { CertificationCampaignRunId = run.Id, ConnectorId = connector.Id,
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1), Status = "Incomplete" };
        var account = new Account { Username = "prueba-retiro-" + Guid.NewGuid().ToString("N"), PersonId = person.Id,
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.AddRange(execution, account); await db.SaveChangesAsync();
        var observation = new AccountDiscoveryObservation { AccountDiscoveryExecutionId = execution.Id,
            ExternalAccountId = "identidad-sintetica-retiro", AccountName = account.Username, AccountId = account.Id, PersonId = person.Id };
        db.Add(observation);
        db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId, Source = "AccountNamePolicy" });
        await db.SaveChangesAsync();
        var decision = new AccountOwnershipResolution { AccountDiscoveryObservationId = observation.Id,
            PersonId = person.Id, DecidedBySysUserId = actor.Id, Reason = "Historia sintética para probar el retiro del agregado" };
        db.Add(decision); await db.SaveChangesAsync();
        observation.AccountOwnershipResolutionId = decision.Id; await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }
}
