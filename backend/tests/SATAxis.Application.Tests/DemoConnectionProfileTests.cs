using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.TestData.Sets.Demo;

namespace SATAxis.Application.Tests;

public sealed class DemoConnectionProfileTests
{
    [Theory]
    [InlineData("DirectoryConnectionProfile", "TestDataDirectoryConnectionProtected", "TestData.Demo.DirectoryConnectionProtected", "ActiveDirectoryLdap", "baseDn", "OU=SATAxis", false)]
    [InlineData("DirectoryConnectionProfile", "TestDataDirectoryConnectionProtected", "TestData.Demo.DirectoryConnectionProtected", "ActiveDirectoryLdap", "baseDn", "OU=SATAxis", true)]
    [InlineData("SqlConnectionProfile", "TestDataSqlConnectionProtected", "TestData.Demo.SqlConnectionProtected", "SqlServer", "sqlDatabase", "BancoFederalGestionComercial", false)]
    [InlineData("SqlConnectionProfile", "TestDataSqlConnectionProtected", "TestData.Demo.SqlConnectionProtected", "SqlServer", "sqlDatabase", "BancoFederalGestionComercial", true)]
    [InlineData("SatControlStageConnectionProfile", "TestDataSatControlStageConnectionProtected", "TestData.Demo.SatControlStageConnectionProtected", "SqlServer", "sqlDatabase", "SATCS", false)]
    [InlineData("SatControlStageConnectionProfile", "TestDataSatControlStageConnectionProtected", "TestData.Demo.SatControlStageConnectionProtected", "SqlServer", "sqlDatabase", "SATCS", true)]
    [InlineData("SoftwareSecurityConnectionProfile", "TestDataSoftwareSecurityConnectionProtected", "TestData.Demo.SoftwareSecurityConnectionProtected", "SqlServer", "sqlDatabase", "SoftwareSecurity", false)]
    [InlineData("SoftwareSecurityConnectionProfile", "TestDataSoftwareSecurityConnectionProtected", "TestData.Demo.SoftwareSecurityConnectionProtected", "SqlServer", "sqlDatabase", "SoftwareSecurity", true)]
    public async Task SavedAuthenticationCannotRestoreTheOtherSetDestination(string field, string defaultKey,
        string ownKey, string type, string destinationKey, string destination, bool ownProfile)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva",
            ["TestData:Demo:DirectoryConnectionProfilePath"] = "", ["TestData:DirectoryConnectionProfilePath"] = "",
            ["TestData:Demo:SqlConnectionProfilePath"] = "", ["TestData:SqlConnectionProfilePath"] = "",
            ["TestData:Demo:SatControlStageConnectionProfilePath"] = "", ["TestData:SatControlStageConnectionProfilePath"] = "",
            ["TestData:Demo:SoftwareSecurityConnectionProfilePath"] = "", ["TestData:SoftwareSecurityConnectionProfilePath"] = ""
        }).Build();
        var protector = new ConfigurationSecretProtector(configuration);
        var protectedCredential = protector.Protect("credencial-ficticia-perfil-demo");
        var profileValue = protector.Protect(JsonSerializer.Serialize(new
        {
            Type = type,
            ConfigurationJson = JsonSerializer.Serialize(new Dictionary<string, string>
            { [destinationKey] = destination + "_PR1", ["userFilter"] = "PR1_filter", ["username"] = "usuario-ficticio" }),
            Parameters = new[]
            {
                new { Key = "password", Value = protectedCredential, ValueType = "Protected", IsSensitive = true, Description = "Credencial ficticia" },
                new { Key = destinationKey, Value = destination + "_PR1", ValueType = "String", IsSensitive = false, Description = "Destino anterior" }
            }
        }));
        db.SystemParameters.Add(new SystemParameter { Key = ownProfile ? ownKey : defaultKey,
            Value = profileValue, ValueType = "Protected", IsSensitive = true });
        var platform = new TechnicalPlatform { Code = "PERFIL", Name = "Plataforma del perfil" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión del perfil", Type = type,
            TechnicalPlatformId = platform.Id, ConfigurationJson = JsonSerializer.Serialize(new Dictionary<string, string>
            { [destinationKey] = destination, ["userFilter"] = "FiltroDemo", ["username"] = "usuario-inicial", ["credentialSource"] = "Manual" }) };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var generator = new DemoTestDataSet(db, null!, null!, null!, protector, configuration);
        var generatorType = typeof(DemoTestDataSet);
        var manifestType = generatorType.GetNestedType("TestDataManifest", BindingFlags.NonPublic)!;
        var manifest = Activator.CreateInstance(manifestType, nonPublic: true)!;
        var profile = generatorType.GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var apply = generatorType.GetMethod("ApplySavedTestTechnicalConnectionAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)apply.Invoke(generator, [manifest, connection, profile, CancellationToken.None])!;
        using var restored = JsonDocument.Parse(connection.ConfigurationJson);
        Assert.Equal(destination, restored.RootElement.GetProperty(destinationKey).GetString());
        Assert.Equal("FiltroDemo", restored.RootElement.GetProperty("userFilter").GetString());
        Assert.Equal("usuario-ficticio", restored.RootElement.GetProperty("username").GetString());
        Assert.Equal("Manual", restored.RootElement.GetProperty("credentialSource").GetString());
        var credential = Assert.Single(await db.TechnicalConnectionParameters.ToArrayAsync());
        Assert.Equal("password", credential.Key);
        Assert.True(credential.IsSensitive);
        Assert.Equal(protectedCredential, credential.Value);
        var profileKey = ownProfile ? ownKey : defaultKey;
        Assert.Equal(profileValue, (await db.SystemParameters.SingleAsync(parameter => parameter.Key == profileKey)).Value);
    }
}
