using System.ComponentModel;
using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExternalOperationErrorDiagnosticsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestedCancellationDoesNotCreateTechnicalDiagnostics(bool hasResult)
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisCancelledDiagnostic_" + Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), configuration, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();
        var interrupted = new OperationCanceledException("Lectura cancelada por la prueba.", stopping.Token);
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => hasResult
            ? errors.RunAsync(new("SQL Server", "Consultar accesos"), () => Task.FromException<int>(interrupted), cancellationToken: stopping.Token)
            : errors.RunAsync(new("SQL Server", "Consultar accesos"), () => Task.FromException(interrupted), cancellationToken: stopping.Token));
        Assert.Same(interrupted, error);
        Assert.Null(ExternalOperationErrorDiagnostics.TryGetCaptured(error));
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void UnknownErrorsRetainEveryCauseTheOriginalMessageAndTrace()
    {
        Exception first;
        try { throw new InvalidOperationException("Columna RoleUsuarios_ID obligatoria. password=ocultar\nMás detalle de la plataforma."); }
        catch (Exception caught) { first = caught; }
        var error = new AggregateException("Fallo externo", first, new Win32Exception(1234, "Error poco común"));
        var diagnostic = ExternalOperationErrorDiagnostics.Build(error, new("Proveedor futuro", "Asignar acceso"), "correlacion-prueba");
        Assert.Equal(3, diagnostic.Causes.Count);
        Assert.Contains(diagnostic.Causes, cause => cause.NativeCode == "1234");
        Assert.Contains("RoleUsuarios_ID", diagnostic.Trace);
        Assert.Contains("UnknownErrorsRetain", diagnostic.Trace);
        Assert.Contains("Más detalle", diagnostic.Trace);
        Assert.DoesNotContain("ocultar", JsonSerializer.Serialize(diagnostic));
    }

    [Theory]
    [InlineData("password", "clave con espacios")]
    [InlineData("api_key", "secreto-literal")]
    [InlineData("Authorization", "Bearer token-test")]
    public void KnownSecretsAreRemovedEvenWhenProviderEchoesThemWithoutLabels(string key, string secret)
    {
        var diagnostic = ExternalOperationErrorDiagnostics.Build(new Exception($"Dato rechazado: {secret}. Columna real."),
            new("Proveedor", "Consultar"), "prueba", ExternalOperationErrorRedactor.Secrets(new Dictionary<string, string> { [key] = secret }));
        Assert.DoesNotContain(secret, diagnostic.Trace);
        Assert.Contains("Columna real", diagnostic.Trace);
    }

    [Fact]
    public void ProviderCodesAreEvidenceAndDoNotRequireAnInterpretation()
    {
        var http = ExternalOperationErrorDiagnostics.Build(new HttpRequestException("Respuesta exacta", null, (HttpStatusCode)599), new("REST", "Consultar"), "prueba");
        Assert.Equal("599", Assert.Single(http.Causes).NativeCode);
        var smtp = ExternalOperationErrorDiagnostics.Build(new SmtpException(SmtpStatusCode.MailboxUnavailable, "Buzón rechazado por política externa"), new("SMTP", "Enviar"), "prueba");
        Assert.Equal("550", Assert.Single(smtp.Causes).NativeCode);
        Assert.Equal("Buzón rechazado por política externa", smtp.Causes[0].Message);
    }

    [Fact]
    public async Task RealSqlConstraintAndPreviewErrorsArePersistedInAuditWithTheNativeCause()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisExternalErrorsTest_" + Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddScoped(_ => fixture.CreateContext());
        using var provider = services.BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), configuration, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        await using var db = fixture.CreateContext();
        try
        {
            var connectionString = db.Database.GetConnectionString()!;
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.ExternalErrorTest (RoleUsuarios_ID bigint NOT NULL, UserID nvarchar(50) NOT NULL);");
            await db.Database.ExecuteSqlRawAsync("CREATE USER [external_error_user] WITHOUT LOGIN; CREATE ROLE [external_error_role];");
            var task = new AccessRemediationTask { TaskNumber = "EXT-ERROR-TEST", Status = "Running" };
            db.AccessRemediationTasks.Add(task);
            await db.SaveChangesAsync();
            var job = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                Status = ExecutionQueueStatuses.Running, JobType = ExecutionQueueTypes.AccessRemediationExecution, CorrelationId = "trabajo-error-nativo" };
            db.ExecutionQueueItems.Add(job);
            await db.SaveChangesAsync();
            var payload = new Dictionary<string, string> { ["correlationId"] = task.PublicId.ToString("D") };
            var commands = new AccessImpactService.TechnicalAccessRuntimeCommand(1, "Prueba de restricción", "TechnicalPermission", 1, 1,
                "", "INSERT dbo.ExternalErrorTest (UserID) VALUES (N'usuario-prueba');", "", "", "", "Automatic", 30, 0, "Executor");
            await using var lookupConnection = new SqlConnection(connectionString);
            await lookupConnection.OpenAsync();
            await using var identityCommand = new SqlCommand("SELECT " + SqlNativeAccessReader.PrincipalIdentitySql
                + " FROM sys.database_principals WHERE name=N'external_error_user';", lookupConnection);
            var accountIdentity = Assert.IsType<string>(await identityCommand.ExecuteScalarAsync());
            var exception = await Assert.ThrowsAsync<SqlException>(() => SqlNativeAccessExecutor.ExecuteAsync(connectionString,
                new("SqlDatabaseRole", "external_error_role", "", "external_error_user", accountIdentity), "Grant", payload, 30,
                () => payload["externalMutationStarted"] = "true", _ => Task.CompletedTask, CancellationToken.None, commands));
            Assert.Equal(515, exception.Number);
            Assert.True(Assert.IsType<bool>(exception.Data["SATAxis.ExternalTransactionRolledBack"]));
            var impact = new AccessImpactService(db, null!, null!, null!, externalErrors: errors);
            var capture = typeof(AccessImpactService).GetMethod("CapturePlatformFailureAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var platform = new TechnicalPlatform { Code = "PLAT-PRUEBA", Name = "Plataforma de prueba" };
            db.TechnicalPlatforms.Add(platform);
            await db.SaveChangesAsync();
            var transport = new TechnicalConnection { Code = "CONEXION-PRUEBA", Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
            db.TechnicalConnections.Add(transport);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "SQL-PRUEBA", TechnicalConnectionId = transport.Id };
            db.Connectors.Add(connector);
            await db.SaveChangesAsync();
            var result = await (Task<AccessImpactService.PlatformExecutionResult>)capture.Invoke(impact,
                [connector, "Grant", payload, AccessImpactService.PlatformExecutionResult.Failed("Resumen adicional"), exception])!;
            Assert.NotNull(result.ExternalError);
            Assert.True(result.ExternalError.Context.TransactionRolledBack);
            Assert.Equal(job.PublicId, result.ExternalError.Context.JobId);
            Assert.Contains("RoleUsuarios_ID", result.StructuredOutputJson);
            // Un consumidor posterior no debe duplicar ni reemplazar el origen.
            await errors.CaptureAsync(exception, new("Otro consumidor", "Traducir error"));
            var classifier = new ExecutionFailureClassifier().Classify(exception);
            Assert.Contains("515", classifier.TechnicalDetails);
            Assert.Contains("RoleUsuarios_ID", classifier.TechnicalDetails);
            Assert.DoesNotContain("instalador", classifier.UserAction, StringComparison.OrdinalIgnoreCase);
            // Fallo desconocido después de una escritura: conservar causa y reversión real.
            var afterWrite = await Assert.ThrowsAsync<SqlException>(() => SqlNativeAccessExecutor.ExecuteAsync(connectionString,
                new("SqlDatabaseRole", "external_error_role", "", "external_error_user", accountIdentity), "Grant", payload, 30,
                () => payload["externalMutationStarted"] = "true", _ => Task.CompletedTask, CancellationToken.None,
                commands with { GrantCommandTemplate = "INSERT dbo.ExternalErrorTest (RoleUsuarios_ID, UserID) VALUES (1, N'usuario-prueba'); THROW 51420, N'Fallo externo desconocido después de escribir', 1;" }));
            var rolledBack = await (Task<AccessImpactService.PlatformExecutionResult>)capture.Invoke(impact,
                [connector, "Grant", payload, AccessImpactService.PlatformExecutionResult.Failed("Resumen adicional"), afterWrite])!;
            Assert.True(rolledBack.ExternalError!.Context.TransactionRolledBack);
            Assert.Contains(rolledBack.ExternalError.Causes, cause => cause.NativeCode == "51420");
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.ExternalErrorTest").SingleAsync());
            var reader = new ExternalSqlReadService(errors);
            var previewRunId = Guid.NewGuid();
            using (errors.UseContext(new("SQL Server", "Probar Conector", connector.Code, connector.PublicId, RunId: previewRunId)))
            await Assert.ThrowsAsync<SqlException>(() => reader.PreviewAsync(new Dictionary<string, object?>
            {
                ["connectionString"] = connectionString, ["accountSource"] = "SqlTable", ["accountTableSchema"] = "dbo",
                ["accountTable"] = "TablaQueNoExiste", ["accountIdColumn"] = "Id", ["accountNameColumn"] = "UserName",
                ["mechanisms"] = JsonSerializer.Serialize(new[] { new ConnectorAccessMechanismConfiguration
                    { Id = Guid.NewGuid(), Name = "Tabla de prueba", Kind = "SqlEntitlementTable", Enabled = true,
                        Schema = "dbo", Table = "ExternalErrorTest", AccountColumn = "UserID", AccessColumn = "RoleUsuarios_ID", AccountKey = "Name" } })
            }));
            var logs = await db.AuditLogs.AsNoTracking().Where(log => log.Action == "ExternalOperationFailed").OrderBy(log => log.Id).ToArrayAsync();
            Assert.Equal(3, logs.Length);
            Assert.Equal("515", logs[0].ErrorCode);
            Assert.Contains("RoleUsuarios_ID", logs[0].NewValuesJson);
            Assert.Contains("SqlException", logs[0].NewValuesJson);
            Assert.DoesNotContain("credenciales protegidas", logs[0].NewValuesJson);
            Assert.Equal("51420", logs[1].ErrorCode);
            Assert.Contains("TablaQueNoExiste", logs[2].NewValuesJson);
            Assert.Equal("208", logs[2].ErrorCode);
            var previewDiagnostic = JsonSerializer.Deserialize<ExternalOperationErrorDiagnostic>(logs[2].NewValuesJson,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(connector.PublicId, previewDiagnostic.Context.ConnectorId);
            Assert.Equal(previewRunId, previewDiagnostic.Context.RunId);
            Assert.Equal(connector.Code, previewDiagnostic.Context.Target);
            Assert.Equal("trabajo-error-nativo", logs[0].CorrelationId);
            var jobLogs = await db.ExecutionQueueItemLogs.AsNoTracking().Where(log => log.ExecutionQueueItemId == job.Id).OrderBy(log => log.Id).ToArrayAsync();
            Assert.Equal(2, jobLogs.Length);
            var jobLog = jobLogs[0];
            Assert.Contains("515", jobLog.DetailsJson);
            Assert.Contains("RoleUsuarios_ID", jobLog.DetailsJson);
            Assert.Equal(3, File.ReadAllLines(Assert.Single(Directory.GetFiles(directory))).Length);
        }
        finally
        {
            var resolved = Path.GetFullPath(directory);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), resolved, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }

    [Fact]
    public async Task ProcessFailuresRemainAuditableWhenTheDatabaseIsUnavailable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisExternalErrorsTest_" + Guid.NewGuid().ToString("N"));
        using var provider = new ServiceCollection().BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), configuration, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        try
        {
            var jobId = Guid.NewGuid();
            var connectorId = Guid.NewGuid();
            ExternalOperationErrorDiagnostic result;
            using (errors.UseContext(new("Worker", "Trabajo de captura", JobId: jobId, CorrelationId: "correlacion-worker")))
            using (errors.UseContext(new("Conector", "Capturar", "CONN-PRUEBA", connectorId)))
            {
                await Task.Yield();
                result = await errors.CaptureResultAsync(new("CommandLine", "Consultar estado externo"), "Proceso fallido",
                    "Error original de una herramienta nueva. token=ocultar", "Salida original", 73, secrets: ["ocultar"]);
            }
            Assert.Equal(jobId, result.Context.JobId);
            Assert.Equal(connectorId, result.Context.ConnectorId);
            Assert.Equal("correlacion-worker", result.CorrelationId);
            Assert.Equal("CommandLine", result.Context.Provider);
            var independent = await errors.CaptureResultAsync(new("HTTP", "Otra operación"), "Otra causa externa");
            Assert.Null(independent.Context.JobId);
            Assert.Null(independent.Context.ConnectorId);
            var persisted = File.ReadAllText(Assert.Single(Directory.GetFiles(directory)));
            Assert.Contains("Error original de una herramienta nueva", persisted);
            Assert.Contains("Salida original", persisted);
            Assert.DoesNotContain("ocultar", persisted);
            Assert.Equal(73, result.ExitCode);
        }
        finally
        {
            var resolved = Path.GetFullPath(directory);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), resolved, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }
}
