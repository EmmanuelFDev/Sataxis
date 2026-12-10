using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapFailureDiagnosticTests
{
    [Theory]
    [InlineData("Contraseña con espacios ñ")]
    [InlineData("clave\\con\"comillas")]
    [InlineData("clave\r\ncon saltos")]
    public void RemovesCredentialsBeforeTruncatingWithoutLosingTheSapCause(string secret)
    {
        var escaped = secret.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        var message = $"NOT_AUTHORIZED: RFC_READ_TABLE. {secret}; {escaped}; USER=OTRO; PASSWORD=otra clave; Bearer token123";
        var clean = SapDiagnosticSanitizer.Clean(message, secret);
        Assert.Contains("NOT_AUTHORIZED", clean);
        Assert.Contains("RFC_READ_TABLE", clean);
        Assert.DoesNotContain(secret, clean);
        Assert.DoesNotContain(escaped, clean);
        Assert.DoesNotContain("otra clave", clean);
        Assert.DoesNotContain("OTRO", clean);
        Assert.DoesNotContain("token123", clean);
        Assert.DoesNotContain(secret[..5], SapDiagnosticSanitizer.Clean(new string('x', 8190) + secret, secret));
    }

    [Fact]
    public async Task MissingBridgeReportsTransportFailureWithoutInventingAnRfc()
    {
        var client = new SapRoleClient(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "SAP.exe"));
        var response = await client.PreviewUserRolesAsync(SapRoleClientTests.Configuration());
        Assert.False(response.Success);
        Assert.NotNull(response.Diagnostic);
        Assert.Equal(response.ErrorCode, response.Diagnostic.NativeCode);
        Assert.Equal("Consultar muestra de cuentas y roles SAP", response.Diagnostic.Operation);
        Assert.Empty(response.Diagnostic.RfcName);
    }

    [Fact]
    public async Task PipePreviewHistoryAndAuditPreserveTheSameSanitizedCause()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using var db = new SataxisDbContext(options);
        var platform = new TechnicalPlatform { Code = "SAP", Name = "SAP" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SAP", Name = "SAP", Type = "SapRoles", TechnicalPlatformId = platform.Id,
            ConfigurationJson = JsonSerializer.Serialize(new { host = "diagnosticfailure", systemNumber = "00", client = "001", language = "ES", username = "TECNICO" }) };
        db.Add(connection); await db.SaveChangesAsync();
        db.TechnicalConnectionParameters.Add(new() { TechnicalConnectionId = connection.Id, Key = "password", IsSensitive = true, Value = "protegido" });
        var connector = new Connector { Code = "SAP", Name = "SAP", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisSapDiagnostic_" + Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection(); services.AddScoped(_ => new SataxisDbContext(options));
        using var provider = services.BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), configuration, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        var protector = new Protector();
        var capture = new ConnectorCaptureService(db, null!, protector, null!, NullLogger<ConnectorCaptureService>.Instance,
            externalErrors: errors, sapRoles: new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var console = new ConnectorConsoleApplicationService(db, null!, protector, null!, externalErrors: errors, capture: capture);
        try
        {
            var response = await console.PreviewAsync(connector.PublicId, null);
            Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
            var run = await db.ConnectorRuns.SingleAsync();
            var payload = JsonSerializer.SerializeToElement(response.Value);
            Assert.Equal(run.ErrorCount, payload.GetProperty("errorCount").GetInt32());
            Assert.Equal(1, run.ErrorCount);
            var log = await db.ConnectorRunLogs.SingleAsync();
            var audit = await db.AuditLogs.SingleAsync(x => x.Action == "ExternalOperationFailed");
            var history = JsonSerializer.Deserialize<ExternalOperationErrorDiagnostic>(log.DetailsJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(run.Id, log.ConnectorRunId);
            Assert.Equal(run.PublicId, history.Context.RunId);
            Assert.Equal("RFC_READ_TABLE", history.Context.RfcName);
            Assert.Equal("USR02", history.Context.TableName);
            Assert.Equal("Ejecutar RFC", history.Context.Phase);
            Assert.Equal("Consultar muestra de cuentas y roles SAP", history.Context.Operation);
            Assert.Equal("NOT_AUTHORIZED", Assert.Single(history.Causes).NativeCode);
            Assert.Contains("S_TABU_DIS", history.Causes[0].Message);
            Assert.Contains("RfcAbapException", history.Causes[0].Type);
            Assert.Equal(log.DetailsJson, audit.NewValuesJson);
            var json = JsonSerializer.Serialize(response);
            foreach (var text in new[] { json, log.DetailsJson, audit.NewValuesJson, run.Summary, File.ReadAllText(Assert.Single(Directory.GetFiles(directory))) })
            {
                Assert.Contains("NOT_AUTHORIZED", text);
                Assert.DoesNotContain("Clave ficticia", text);
                Assert.DoesNotContain("TECNICO", text);
            }
            Assert.Empty(await db.DetectedTechnicalAccesses.ToListAsync());
            Assert.Equal(ConnectorRunStatuses.Failed, run.Status);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class Protector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => value == "protegido";
        public string Protect(string? value) => "protegido";
        public string Unprotect(string? value) => "Clave ficticia ñ con espacios";
    }
}
