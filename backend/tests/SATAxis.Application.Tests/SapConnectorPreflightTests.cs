using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Application.Configuration;

namespace SATAxis.Application.Tests;

public sealed class SapConnectorPreflightTests
{
    [Fact]
    public async Task ConnectionTestUsesProtectedCredentialAndDoesNotCreateObservedAccess()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using var db = new SataxisDbContext(options);
        var platform = new TechnicalPlatform { Code = "SAP", Name = "SAP" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "SAP", Name = "SAP", Type = "SapRoles", TechnicalPlatformId = platform.Id,
            ConfigurationJson = "{\"host\":\"inspect\",\"systemNumber\":\"00\",\"client\":\"001\",\"language\":\"ES\",\"username\":\"TECNICO\"}"
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        db.TechnicalConnectionParameters.Add(new() { TechnicalConnectionId = connection.Id, Key = "password", IsSensitive = true, Value = "protegido-ficticio" });
        var connector = new Connector { Code = "SAP", Name = "SAP", TechnicalConnectionId = connection.Id };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var service = new ConnectorCaptureService(db, null!, new TestProtector(), null!, NullLogger<ConnectorCaptureService>.Instance,
            sapRoles: new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var result = await service.TestAsync(connector.PublicId);
        Assert.True(result.Success, result.Message);
        Assert.Equal(true, result.Details["sapConnectionVerified"]);
        Assert.DoesNotContain("Clave ficticia", JsonSerializer.Serialize(result));
        Assert.Empty(await db.DetectedTechnicalAccesses.ToListAsync());
        Assert.Empty(await db.ConnectorRuns.ToListAsync());
    }

    private sealed class TestProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => value == "protegido-ficticio";
        public string Protect(string? plainText) => "protegido-ficticio";
        public string Unprotect(string? protectedOrPlainText)
        {
            Assert.Equal("protegido-ficticio", protectedOrPlainText);
            return "Clave ficticia ñ con espacios";
        }
    }

    [Theory]
    [InlineData("SapRoles", false)]
    [InlineData("SapRoles", true)]
    [InlineData("SapHana", false)]
    [InlineData("SapHana", true)]
    public async Task MissingSdkNeverReportsSuccessfulConnectionOrInventsObservedRoles(string type, bool simulated)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using var db = new SataxisDbContext(options);
        var platform = new TechnicalPlatform { Code = "SAP", Name = "SAP" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "SAP_RFC", Name = "SAP RFC", Type = type, TechnicalPlatformId = platform.Id,
            ConfigurationJson = JsonSerializer.Serialize(new { host = "sap.example.invalid", systemNumber = "00", client = "001", language = "ES" })
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "SAP_ROLES", Name = "Roles SAP", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = simulated ? "{\"mode\":\"TestData\",\"testData\":true}" : "{}"
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var service = new ConnectorCaptureService(db, null!, null!, null!, NullLogger<ConnectorCaptureService>.Instance,
            sapRoles: new SapRoleClient(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "SapBridge.exe")));

        var result = await service.TestAsync(connector.PublicId);
        Assert.False(result.Success);
        Assert.Contains("Falta el auxiliar SAP", result.Message);
        Assert.Equal(false, result.Details["sapConnectionVerified"]);
        Assert.Equal(false, result.Details["rfcAdapterAvailable"]);
        var preview = await service.PreviewAsync(connector.PublicId);
        Assert.False(preview.Success);
        Assert.Empty(await db.DetectedTechnicalAccesses.ToListAsync());
        Assert.Empty(await db.ConnectorRuns.ToListAsync());
    }
}
