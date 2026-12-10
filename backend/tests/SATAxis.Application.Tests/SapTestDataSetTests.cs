using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.TestData;
using SATAxis.Application.Configuration;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.TestData.Sets.Default;
using SATAxis.Infrastructure.TestData.Sets.Demo;

namespace SATAxis.Application.Tests;

public sealed class SapTestDataSetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapSeedUsesFourZonalManagersAndDirectRolesWithoutInventingObservations(bool demo)
    {
        await using var db = Database();
        var configuration = Configuration();
        var protector = new ConfigurationSecretProtector(configuration);
        var generator = Generator(db, protector, configuration, demo);
        var manifest = Manifest(generator);
        var directory = new TechnicalPlatform { Code = "PLAT_WINDOWS_AD", Name = "AD" };
        db.BusinessApplications.Add(new BusinessApplication { Code = "SATAXIS-TEST-APP-COMM", Name = "Gestión Comercial" });
        var labor = new LaborRole { Code = "RLAB_GERENTE_ZONAL", Name = "Gerente Zonal" };
        db.AddRange(directory, labor);
        await db.SaveChangesAsync();
        var sequences = new[] { 1, 2, 3, 173, 174 };
        var stems = new[] { "macosta", "jgarcia", "lsosa", "csuarez", "falvarez" };
        for (var i = 0; i < sequences.Length; i++)
        {
            var person = new Person { EmployeeNumber = demo
                ? SATAxis.Application.TestData.Sets.Demo.TestDataScenarioPolicy.EmployeeNumber(sequences[i])
                : SATAxis.Application.TestData.Sets.Default.TestDataScenarioPolicy.EmployeeNumber(sequences[i]) };
            db.Add(person);
            await db.SaveChangesAsync();
            var main = new Account { PersonId = person.Id, TechnicalPlatformId = directory.Id,
                Username = stems[i] + (demo ? "" : "_pr1"), IsMainAccount = true };
            db.Add(main);
            if (i > 0) db.PersonAdditionalLaborRoleAssignments.Add(new PersonAdditionalLaborRoleAssignment
                { PersonId = person.Id, LaborRoleId = labor.Id, AssignmentReason = "Gerente Zonal del escenario aislado" });
            await db.SaveChangesAsync();
            manifest.GetType().GetMethod("AddId")!.MakeGenericMethod(typeof(Account)).Invoke(manifest, [main.Id]);
        }
        await Invoke(generator, "SeedSapRolesAsync", manifest, CancellationToken.None);
        var connection = await db.TechnicalConnections.SingleAsync();
        using var settings = JsonDocument.Parse(connection.ConfigurationJson);
        Assert.Equal("SVC_SATAXIS_ejemplo", settings.RootElement.GetProperty("username").GetString());
        var connector = await db.Connectors.SingleAsync();
        Assert.False(connector.ReadOnlyMode);
        Assert.True(connector.SupportsRemediation);
        using var operational = JsonDocument.Parse(connector.OperationalConfigurationJson);
        Assert.Equal("{{Upper(MainAccountName)}}", operational.RootElement.GetProperty("accountNamePolicyExpression").GetString());
        Assert.False(operational.RootElement.GetProperty("accountNamePolicyCaseSensitive").GetBoolean());
        var mechanismId = operational.RootElement.GetProperty("mechanisms")[0].GetProperty("id").GetGuid();
        Assert.Empty(await db.TechnicalRoles.ToArrayAsync());
        var permissions = await db.TechnicalPermissions.OrderBy(permission => permission.Code).ToArrayAsync();
        Assert.Equal(new[] { "SAP_BC_BATCH_ADMIN", "SAP_BC_ENDUSER", "SAP_BC_SPOOL_ADMIN", "SAP_BC_SRV_USER" }, permissions.Select(permission => permission.Code));
        var application = await db.BusinessApplications.SingleAsync();
        Assert.Equal("SATAXIS-TEST-APP-COMM", application.Code);
        Assert.All(permissions, permission =>
        {
            Assert.Equal(application.Id, permission.BusinessApplicationId);
            Assert.Equal(connector.Id, permission.ConnectorId);
            Assert.Equal("SapRoleProfile", permission.Action);
            Assert.Equal(mechanismId, permission.AccessMechanismId);
        });
        Assert.Equal(4, await db.TechnicalAccessResources.CountAsync());
        Assert.All(await db.TechnicalAccessResources.ToArrayAsync(), resource =>
        {
            Assert.Equal("SapRole", resource.ExternalReferenceType);
            Assert.Equal("000", resource.ExternalScope);
            Assert.Empty(resource.ResolvedExternalReference);
        });
        var expected = await db.LaborRoleTechnicalPermissionRequirements.ToArrayAsync();
        Assert.Equal(3, expected.Length);
        Assert.All(expected, requirement => Assert.Equal(labor.Id, requirement.LaborRoleId));
        Assert.Equal(permissions.Where(permission => permission.Code != "SAP_BC_SPOOL_ADMIN").Select(permission => permission.Id).Order(),
            expected.Select(requirement => requirement.TechnicalPermissionId).Order());
        Assert.Equal(16, await db.TechnicalPermissionOperations.CountAsync());
        var accounts = await db.Accounts.Where(account => account.TechnicalPlatformId == connection.TechnicalPlatformId)
            .OrderBy(account => account.Username).ToArrayAsync();
        Assert.Equal(stems.Skip(1).Select(name => (name + (demo ? "" : "_pr1")).ToUpperInvariant()).Order(),
            accounts.Select(account => account.Username));
        Assert.All(accounts, account => { Assert.False(account.IsMainAccount); Assert.Null(account.CreatedOnPlatformAt); });
        Assert.All(await db.AccountTechnicalConnections.ToArrayAsync(), link =>
        {
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, link.ResolutionStatus);
            Assert.Null(link.ExternalAccountId);
            Assert.Null(link.LastReconciledAt);
        });
        foreach (var account in accounts)
        {
            var calculation = await new EffectiveAccessCalculationService(db).CalculateAsync(account.PersonId!.Value, DateTimeOffset.UtcNow, default);
            Assert.NotNull(calculation);
            Assert.Equal(3, calculation.Permissions.Count(permission => permission.ExpectedOrigins.Count > 0));
            Assert.DoesNotContain(calculation.Permissions, permission => permission.Code == "SAP_BC_SPOOL_ADMIN" && permission.ExpectedOrigins.Count > 0);
            Assert.All(calculation.Permissions, permission => Assert.Contains(permission.AccessId, permissions.Select(row => row.Id)));
        }
        await Invoke(generator, "SeedExpectedAccountRecipientsAsync", manifest, DateTimeOffset.UtcNow,
            NullTestDataProgressReporter.Instance, CancellationToken.None,
            ApplicationConnectorAccountRecipientSelectionSources.AutomaticUniqueCandidate);
        var recipients = await db.ApplicationConnectorAccountRecipients.ToArrayAsync();
        Assert.Equal(4, recipients.Length);
        Assert.All(recipients, recipient => Assert.Equal(ApplicationConnectorAccountRecipientSelectionSources.AutomaticUniqueCandidate, recipient.SelectionSource));
        Assert.Empty(await db.TechnicalRoleCompositions.ToArrayAsync());
        Assert.Empty(await db.AccountTechnicalRoleAssignments.ToArrayAsync());
        Assert.Empty(await db.ConnectorRuns.ToArrayAsync());

        // Los sets deben poder remediar un faltante sin precargar una observación
        // ni una autorización Manual que esconda un defecto del flujo productivo.
        var remediation = new AccessRemediationTaskService(db, null!, null!, null!);
        foreach (var account in accounts)
        foreach (var permission in permissions.Where(x => x.Code != "SAP_BC_SPOOL_ADMIN"))
        {
            var deviation = new AccessDeviation { DeviationNumber = $"QA-{account.Id}-{permission.Id}",
                PersonId = account.PersonId, AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalPlatformId = account.TechnicalPlatformId, BusinessApplicationId = application.Id,
                TechnicalPermissionId = permission.Id, DeviationType = "MissingExpectedPermission" };
            db.Add(deviation); await db.SaveChangesAsync();
            var preview = await remediation.PreviewCreationAsync(new(deviation.PublicId, null, null,
                "Grant", "Asignar", IsAutomatic: true, Justification: "Restituir requisito vigente del Gerente Zonal"));
            var sources = JsonSerializer.Deserialize<TechnicalAccessAssignmentSourceContext[]>(preview.AssignmentSourcesSnapshotJson)!;
            Assert.NotEmpty(sources);
            Assert.All(sources, source => Assert.Equal(
                TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment, source.SourceType));
        }
        Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToArrayAsync());
        Assert.Empty(await db.AccountTechnicalPermissionAssignmentSources.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Theory]
    [InlineData(false, "Direct", false)]
    [InlineData(false, "LoadBalanced", false)]
    [InlineData(true, "Direct", false)]
    [InlineData(true, "LoadBalanced", false)]
    [InlineData(false, "Direct", true)]
    [InlineData(true, "LoadBalanced", true)]
    public async Task SapProfilePreservesOnlyTheAgreedServiceAccount(bool demo, string mode, bool anotherUser)
    {
        await using var db = Database();
        var configuration = Configuration();
        var protector = new ConfigurationSecretProtector(configuration);
        var generator = Generator(db, protector, configuration, demo);
        var manifest = Manifest(generator);
        var secret = protector.Protect("credencial-ficticia-sin-acceso-SAP");
        var saved = JsonSerializer.Serialize(new { sapConnectionMode = mode,
            username = anotherUser ? "SAP*" : "SVC_SATAXIS", client = "000",
            host = mode == "Direct" ? "sap.invalid" : null,
            sapMessageServer = mode == "LoadBalanced" ? "sap.invalid" : null });
        var protectedProfile = protector.Protect(JsonSerializer.Serialize(new
        {
            Type = "SapRoles", ConfigurationJson = saved,
            Parameters = new[] { new { Key = "password", Value = secret, ValueType = "Protected", IsSensitive = true, Description = "Prueba" } }
        }));
        db.SystemParameters.Add(new SystemParameter { Key = "TestDataSapConnectionProtected",
            Value = protectedProfile, IsSensitive = true, ValueType = "Protected" });
        var connection = new TechnicalConnection { Type = "SapRoles", Code = "SAP",
            ConfigurationJson = "{\"username\":\"SVC_SATAXIS\"}" };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var profile = generator.GetType().GetField("SapConnectionProfile", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var task = Invoke(generator, "ApplySavedTestTechnicalConnectionAsync", manifest, connection, profile, CancellationToken.None);
        if (anotherUser)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => task);
            Assert.Contains("SVC_SATAXIS", error.Message);
            Assert.DoesNotContain(secret, error.Message);
            Assert.Empty(await db.TechnicalConnectionParameters.ToArrayAsync());
            Assert.DoesNotContain("SAP*", connection.ConfigurationJson);
        }
        else
        {
            await task;
            using var actual = JsonDocument.Parse(connection.ConfigurationJson);
            Assert.Equal(mode, actual.RootElement.GetProperty("sapConnectionMode").GetString());
            Assert.Equal("SVC_SATAXIS", actual.RootElement.GetProperty("username").GetString());
            Assert.Equal(secret, (await db.TechnicalConnectionParameters.SingleAsync()).Value);
        }
        Assert.Equal(protectedProfile, (await db.SystemParameters.SingleAsync(row => row.Key == "TestDataSapConnectionProtected")).Value);
    }

    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-pruebas-sap-zonales",
          ["TestData:SapConnectionProfilePath"] = "" }).Build();

    private static object Generator(SataxisDbContext db, ConfigurationSecretProtector protector, IConfiguration configuration, bool demo)
        => demo ? new DemoTestDataSet(db, null!, null!, null!, protector, configuration)
            : new DefaultTestDataSet(db, null!, null!, null!, protector, configuration);

    private static object Manifest(object generator) => Activator.CreateInstance(
        generator.GetType().GetNestedType("TestDataManifest", BindingFlags.NonPublic)!, nonPublic: true)!;

    private static Task Invoke(object generator, string name, params object[] arguments) =>
        (Task)generator.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(generator, arguments)!;
}
