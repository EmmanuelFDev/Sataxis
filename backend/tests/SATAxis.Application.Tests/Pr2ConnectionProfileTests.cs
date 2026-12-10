using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.TestData.Sets.Pr2;

namespace SATAxis.Application.Tests;

public sealed class Pr2ConnectionProfileTests
{
    [Theory]
    [InlineData("DirectoryConnectionProfile", "TestDataDirectoryConnectionProtected", "TestData.PR2.DirectoryConnectionProtected", "ActiveDirectoryLdap", "baseDn", "OU=SATAxis_PR2,DC=nova,DC=com,DC=ar", false)]
    [InlineData("DirectoryConnectionProfile", "TestDataDirectoryConnectionProtected", "TestData.PR2.DirectoryConnectionProtected", "ActiveDirectoryLdap", "baseDn", "OU=SATAxis_PR2,DC=nova,DC=com,DC=ar", true)]
    [InlineData("SqlConnectionProfile", "TestDataSqlConnectionProtected", "TestData.PR2.SqlConnectionProtected", "SqlServer", "sqlDatabase", "BancoFederalGestionComercial_PR2", false)]
    [InlineData("SqlConnectionProfile", "TestDataSqlConnectionProtected", "TestData.PR2.SqlConnectionProtected", "SqlServer", "sqlDatabase", "BancoFederalGestionComercial_PR2", true)]
    [InlineData("SatControlStageConnectionProfile", "TestDataSatControlStageConnectionProtected", "TestData.PR2.SatControlStageConnectionProtected", "SqlServer", "sqlDatabase", "SATCS_PR2", false)]
    [InlineData("SatControlStageConnectionProfile", "TestDataSatControlStageConnectionProtected", "TestData.PR2.SatControlStageConnectionProtected", "SqlServer", "sqlDatabase", "SATCS_PR2", true)]
    [InlineData("SoftwareSecurityConnectionProfile", "TestDataSoftwareSecurityConnectionProtected", "TestData.PR2.SoftwareSecurityConnectionProtected", "SqlServer", "sqlDatabase", "SoftwareSecurity_PR2", false)]
    [InlineData("SoftwareSecurityConnectionProfile", "TestDataSoftwareSecurityConnectionProtected", "TestData.PR2.SoftwareSecurityConnectionProtected", "SqlServer", "sqlDatabase", "SoftwareSecurity_PR2", true)]
    public async Task SavedAuthenticationCannotRestoreTheOtherSetDestination(string field, string defaultKey,
        string ownKey, string type, string destinationKey, string destination, bool ownProfile)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            // Sólo se prueba la mezcla de configuración, no atomicidad.
            // El ciclo relacional está cubierto por Pr2SqlLoadRemoveReloadPreservesForeignRecordsAndOwnPublicIds.
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva",
            ["TestData:PR2:DirectoryConnectionProfilePath"] = "", ["TestData:DirectoryConnectionProfilePath"] = "",
            ["TestData:PR2:SqlConnectionProfilePath"] = "", ["TestData:SqlConnectionProfilePath"] = "",
            ["TestData:PR2:SatControlStageConnectionProfilePath"] = "", ["TestData:SatControlStageConnectionProfilePath"] = "",
            ["TestData:PR2:SoftwareSecurityConnectionProfilePath"] = "", ["TestData:SoftwareSecurityConnectionProfilePath"] = ""
        }).Build();
        var protector = new ConfigurationSecretProtector(configuration);
        var protectedCredential = protector.Protect("credencial-ficticia-perfil-pr2");
        var profileValue = protector.Protect(JsonSerializer.Serialize(new
        {
            Type = type,
            ConfigurationJson = JsonSerializer.Serialize(new Dictionary<string, string>
            { [destinationKey] = destination.Replace("PR2", "PR1", StringComparison.Ordinal), ["userFilter"] = "PR1_filter", ["username"] = "usuario-ficticio" }),
            Parameters = new[]
            {
                new { Key = "password", Value = protectedCredential, ValueType = "Protected", IsSensitive = true, Description = "Credencial ficticia" },
                new { Key = destinationKey, Value = destination.Replace("PR2", "PR1", StringComparison.Ordinal), ValueType = "String", IsSensitive = false, Description = "Destino anterior" }
            }
        }));
        db.SystemParameters.Add(new SystemParameter { Key = ownProfile ? ownKey : defaultKey,
            Value = profileValue, ValueType = "Protected", IsSensitive = true });
        var platform = new TechnicalPlatform { Code = "PERFIL", Name = "Plataforma del perfil" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión del perfil", Type = type,
            TechnicalPlatformId = platform.Id, ConfigurationJson = JsonSerializer.Serialize(new Dictionary<string, string>
            { [destinationKey] = destination, ["userFilter"] = "FiltroPR2", ["username"] = "usuario-inicial", ["credentialSource"] = "Manual" }) };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var generator = new Pr2TestDataSet(db, null!, null!, null!, protector, configuration);
        var generatorType = typeof(Pr2TestDataSet);
        var manifestType = generatorType.GetNestedType("TestDataManifest", BindingFlags.NonPublic)!;
        var manifest = Activator.CreateInstance(manifestType, nonPublic: true)!;
        var profile = generatorType.GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var apply = generatorType.GetMethod("ApplySavedTestTechnicalConnectionAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)apply.Invoke(generator, [manifest, connection, profile, CancellationToken.None])!;
        using var restored = JsonDocument.Parse(connection.ConfigurationJson);
        Assert.Equal(destination, restored.RootElement.GetProperty(destinationKey).GetString());
        Assert.Equal("FiltroPR2", restored.RootElement.GetProperty("userFilter").GetString());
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
