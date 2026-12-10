using System.Data.Odbc;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveWindowsOdbcTheory, Trait("Category", "LiveConnector")]
    [InlineData("Estable")]
    [InlineData("DSN cambiado")]
    [InlineData("Timeout antes del commit")]
    [InlineData("Timeout después del commit")]
    [InlineData("Sólo lectura")]
    public async Task OdbcDsnRevocationUsesDestinationFrozenByHttpBeforeWorker(string scenario)
    {
        var repoint = scenario == "DSN cambiado";
        var timeout = scenario is "Timeout antes del commit" or "Timeout después del commit";
        var commitBeforeTimeout = scenario == "Timeout después del commit";
        var readOnly = scenario == "Sólo lectura";
        var actor = new RecalculationReader(Guid.NewGuid());
        var secrets = new OdbcTestSecretProtector();
        await using var fixture = new PartialUpdateSqlFixture { ConfigureServices = services =>
            services.AddScoped<SATAxis.Application.Notifications.IUserNotificationCenterService>(provider =>
                new SATAxis.Infrastructure.Operations.UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), actor)) };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var sql = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        await ConfigureOdbcTablesAsync(db);
        using var dsn = new TemporaryOdbcDsn(sql.DataSource, sql.InitialCatalog);

        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        var task = await PrepareRequestedTaskAsync(db, seed);
        var connector = await db.Connectors.Include(value => value.TechnicalConnection)
            .SingleAsync(value => value.Id == task.ConnectorId);
        var permission = await db.TechnicalPermissions.SingleAsync(value => value.Id == seed.AccessId);
        var resource = await db.TechnicalAccessResources.SingleAsync(value => value.Id == permission.TechnicalAccessResourceId);
        var relation = await db.AccountTechnicalConnections.SingleAsync(value => value.Id == task.AccountTechnicalConnectionId);
        const string presence = """
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.OdbcAssignments
                WHERE UserName=@UserName AND AccessCode=@ResourceExternalReference) THEN 1 ELSE 0 END AS bit)
            """;
        const string deleteAssignment = "DELETE FROM dbo.OdbcAssignments WHERE UserName=@UserName AND AccessCode=@ResourceExternalReference";
        var revokeCommand = deleteAssignment;
        if (commitBeforeTimeout)
            revokeCommand += "; COMMIT TRANSACTION";
        if (timeout)
            revokeCommand += "; WAITFOR DELAY '00:00:15';";
        var mechanism = new ConnectorAccessMechanismConfiguration
        {
            Id = Guid.NewGuid(), Name = "Accesos de aplicación", Kind = "SqlCustomCommand",
            Operations =
            [
                new() { OperationType = "Query", CommandTemplate = presence },
                new() { OperationType = "Verify", CommandTemplate = presence },
                new() { OperationType = "Revoke", TimeoutSeconds = timeout ? 5 : 30, CommandTemplate = revokeCommand }
            ]
        };
        connector.TechnicalConnection.Type = TechnicalConnectionTypes.GenericOdbc;
        connector.TechnicalConnection.ConfigurationJson = "{}";
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new
        {
            accountSource = "Custom",
            externalAccountIdType = "Custom",
            mechanisms = new[] { mechanism },
            lookupByNameCommandTemplate = "SELECT UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.OdbcUsers WHERE UserName=@UserName",
            lookupByExternalIdCommandTemplate = "SELECT UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.OdbcUsers WHERE UserName=@ExternalAccountId"
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        relation.ExternalAccountId = null;
        relation.ExternalAccountIdType = null;
        relation.ExternalScope = null;
        relation.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        relation.ResolutionEvidenceJson = "{}";
        permission.Action = resource.ExternalReferenceType = mechanism.Kind;
        permission.AccessMechanismId = mechanism.Id;
        var revoke = await db.TechnicalPermissionOperations.SingleAsync(value => value.TechnicalPermissionId == seed.AccessId
            && value.OperationType == TechnicalPermissionOperationTypes.Revoke);
        const string permissionCommandMarker = "/* comando del Permiso */";
        revoke.ExecutionMode = readOnly ? TechnicalPermissionExecutionModes.Automatic : TechnicalPermissionExecutionModes.InheritConnector;
        if (readOnly)
            revoke.CommandTemplate = permissionCommandMarker + " " + deleteAssignment;
        db.Add(new TechnicalConnectionParameter
        {
            TechnicalConnectionId = connector.TechnicalConnectionId,
            Key = OdbcConnectorTransport.ConnectionStringKey,
            IsSensitive = true,
            Value = secrets.Protect(dsn.ConnectionString)
        });
        var user = new SysUser { PublicId = actor.SysUserPublicId!.Value, Username = actor.Username, IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Remediador", IsActive = true };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = user.Id, SysRoleId = role.Id });
        task.CreatedBySysUserId = user.Id;
        await db.SaveChangesAsync();
        var account = await db.Accounts.AsNoTracking().SingleAsync(value => value.Id == seed.AccountId);
        var identification = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db),
            new EffectiveAccessCalculationService(db), secrets);
        Assert.Equal("cuenta_retorno", await identification.ResolveSqlAccountIdForCaptureAsync(
            account, connector, permission.BusinessApplicationId, default));

        await fixture.StartAsync<AccessRemediationTasksController>(provider =>
        {
            var apiDb = provider.GetRequiredService<SataxisDbContext>();
            return new(null!, null!, new AccessRemediationTaskService(apiDb, PartialUpdateSqlFixture.Audit(apiDb), null!,
                actor, new ExecutionQueueService(apiDb), secrets: secrets));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        if (readOnly)
        {
            connector.ReadOnlyMode = true;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post,
                $"/api/accessremediationtasks/{task.PublicId}/recalculate", """{"comment":"Revisar en modo sólo lectura."}"""));
            await db.Entry(task).ReloadAsync();
            Assert.Equal(AccessRemediationStatuses.Created, task.Status);
            Assert.True(task.IsDryRunOnly);
            Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.EntityType == nameof(AccessRemediationTask)
                && row.EntityId == task.Id));
            connector.ReadOnlyMode = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post,
            $"/api/accessremediationtasks/{task.PublicId}/recalculate", """{"comment":"Preparar la revocación ODBC."}"""));
        Assert.DoesNotContain(dsn.ConnectionString, fixture.LastResponseBody);
        await db.Entry(task).ReloadAsync();
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        var authorized = OdbcOperationDestination.ReadFingerprint(task.EffectiveOperationSnapshotJson);
        Assert.Equal(await ReadDsnDestinationAsync(dsn.ConnectionString), authorized);
        Assert.DoesNotContain(dsn.ConnectionString, task.EffectiveOperationSnapshotJson);

        if (readOnly)
        {
            var effectiveCommand = AccessImpactService.BuildRuntimeCommand(permission, [revoke], "Revoke", connector, []);
            Assert.NotNull(effectiveCommand);
            Assert.Contains(permissionCommandMarker, effectiveCommand.RevokeCommandTemplate);
            connector.ReadOnlyMode = true;
            await db.SaveChangesAsync();
        }

        await using var other = new PartialUpdateSqlFixture();
        if (repoint)
        {
            await other.InitializeAsync();
            await using var otherDb = other.CreateContext();
            await ConfigureOdbcTablesAsync(otherDb);
            dsn.Repoint(new SqlConnectionStringBuilder(otherDb.Database.GetConnectionString()).InitialCatalog);
            OdbcConnection.ReleaseObjectPool();
            Assert.NotEqual(authorized, await ReadDsnDestinationAsync(dsn.ConnectionString));
        }

        await using var workerDb = fixture.CreateContext();
        await using var contenderDb = fixture.CreateContext();
        const string firstWorker = "worker-prueba";
        const string secondWorker = "worker-contendiente";
        var claims = await Task.WhenAll(
            new ExecutionQueueService(workerDb).ClaimNextAsync(firstWorker, TimeSpan.FromMinutes(2)),
            new ExecutionQueueService(contenderDb).ClaimNextAsync(secondWorker, TimeSpan.FromMinutes(2)));
        var item = Assert.Single(claims.Where(claim => claim is not null))!;
        var owner = claims[0] is null ? secondWorker : firstWorker;
        var impact = new AccessImpactService(workerDb, PartialUpdateSqlFixture.Audit(workerDb),
            new EffectiveAccessCalculationService(workerDb), secrets);
        var handler = new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!);
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(item, new SapSqlRuntime(fixture, item.Id, owner), default);
        if (readOnly)
        {
            Assert.False(completion.Success, completion.ResultJson);
            Assert.False(completion.Retryable);
        }
        else if (repoint)
        {
            Assert.False(completion.Success);
            Assert.False(completion.Retryable);
            Assert.True(completion.ErrorMessage.Contains(OdbcOperationDestination.MismatchMessage, StringComparison.Ordinal),
                completion.ErrorMessage + " " + completion.TechnicalDetails);
        }
        else if (timeout)
        {
            Assert.False(completion.Success);
            Assert.False(completion.Retryable);
            using var attempt = JsonDocument.Parse(completion.ResultJson);
            Assert.True(attempt.RootElement.TryGetProperty("retryEvidence", out var evidence),
                completion.ResultJson + " | " + completion.ErrorMessage);
            Assert.True(evidence.GetProperty("ExternalMutationStarted").GetBoolean());
            Assert.True(evidence.GetProperty("ExternalEffectPossible").GetBoolean());
            // El resultado global queda incierto si el comando pudo confirmar un cambio antes del rollback.
            Assert.Equal(JsonValueKind.Null, evidence.GetProperty("TransactionRolledBack").ValueKind);

            var recorded = await workerDb.Set<PlatformAccessChangeEvidence>().AsNoTracking()
                .Where(row => row.ExecutionQueueItemId == item.Id && row.Operation == "Revoke")
                .Select(row => row.ResultJson).ToArrayAsync();
            Assert.Contains(recorded, json =>
            {
                using var platformAttempt = JsonDocument.Parse(json);
                return platformAttempt.RootElement.TryGetProperty("TransactionRolledBack", out var rolledBack)
                    && rolledBack.ValueKind == JsonValueKind.True;
            });
        }
        else
            Assert.True(completion.Success, completion.ErrorMessage + " " + completion.TechnicalDetails);
        await using var completionDb = fixture.CreateContext();
        Assert.NotNull(await new ExecutionQueueService(completionDb)
            .CompleteOwnedByInternalIdAsync(item.Id, owner, completion));

        var assignmentShouldRemain = readOnly || repoint || (timeout && !commitBeforeTimeout);
        Assert.Equal(assignmentShouldRemain ? 1 : 0, await CountOdbcAssignmentsAsync(db));
        if (repoint)
        {
            await using var otherDb = other.CreateContext();
            Assert.Equal(1, await CountOdbcAssignmentsAsync(otherDb));
        }
        await db.Entry(task).ReloadAsync();
        Assert.Equal(authorized, OdbcOperationDestination.ReadFingerprint(task.EffectiveOperationSnapshotJson));
        if (readOnly)
        {
            Assert.NotEqual(AccessRemediationStatuses.Verified, task.Status);
            Assert.False(await completionDb.Set<PlatformAccessChangeEvidence>().AnyAsync(row =>
                row.ExecutionQueueItemId == item.Id && row.Operation == "Revoke" && row.ResultJson.Contains("\"Executed\":true")));
        }
        else
            Assert.Equal(repoint || timeout ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified, task.Status);
        if (timeout)
        {
            Assert.NotNull(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, task.ResultSummary, false));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new ExecutionQueueService(completionDb).RetryByInternalIdAsync(item.Id));
        }

        Assert.NotNull(await new ExecutionQueueService(completionDb)
            .CompleteOwnedByInternalIdAsync(item.Id, owner, completion));
        var receipt = await completionDb.UserNotifications.Include(row => row.Occurrence)
            .SingleAsync(row => row.Occurrence.ExecutionId == item.PublicId && row.Occurrence.Kind == "ProcessResult");
        Assert.Equal(user.Id, receipt.RecipientSysUserId);
        Assert.Equal("Execution", receipt.Occurrence.SourceType);
        Assert.Equal(item.PublicId, receipt.Occurrence.SourceId);
        Assert.Equal(2, await completionDb.NotificationOccurrences.CountAsync(row => row.ExecutionId == item.PublicId));
        Assert.False(await completionDb.NotificationOccurrences.AnyAsync(row => row.SourceType == "Access"
            && row.SourceId == task.PublicId));
        Assert.Equal(task.PublicId, receipt.Occurrence.ResourceId);
        Assert.Equal(nameof(AccessRemediationTask), receipt.Occurrence.ResourceType);
        Assert.Equal(completion.Success ? "Success" : "Error", receipt.Occurrence.Severity);
        Assert.DoesNotContain(dsn.ConnectionString, receipt.Occurrence.Summary);
        var center = new SATAxis.Infrastructure.Operations.UserNotificationCenterService(completionDb, actor);
        var detail = await center.DetailAsync(receipt.PublicId, default);
        Assert.NotNull(detail);
        Assert.Equal(completion.Success ? ExecutionQueueStatuses.Completed : ExecutionQueueStatuses.Failed, detail.CurrentStatus);
        Assert.Equal(actor.SysUserPublicId, detail.Context?.TaskActors?.Requester?.UserId);
        if (completion.Success)
        {
            var run = await completionDb.AutomatedRemediationRuns.AsNoTracking()
                .SingleAsync(row => row.AccessRemediationTaskId == task.Id);
            Assert.Equal(connector.Id, run.ConnectorId);
            Assert.DoesNotContain(dsn.ConnectionString, run.ResultJson);
            using var history = JsonDocument.Parse(run.ResultJson);
            Assert.Contains(history.RootElement.GetProperty("operations").EnumerateArray(), operation =>
                operation.GetProperty("PlatformType").GetString() == TechnicalConnectionTypes.GenericOdbc
                && operation.GetProperty("ConnectorCode").GetString() == connector.Code
                && operation.GetProperty("Verified").GetBoolean());
        }
    }

    private static Task ConfigureOdbcTablesAsync(SataxisDbContext db) => db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE dbo.OdbcUsers (UserName nvarchar(128) NOT NULL PRIMARY KEY);
        CREATE TABLE dbo.OdbcAssignments (UserName nvarchar(128) NOT NULL, AccessCode nvarchar(128) NOT NULL,
            PRIMARY KEY (UserName, AccessCode));
        INSERT dbo.OdbcUsers VALUES (N'cuenta_retorno');
        INSERT dbo.OdbcAssignments VALUES (N'cuenta_retorno', N'rol_retorno');
        """);

    private static Task<int> CountOdbcAssignmentsAsync(SataxisDbContext db)
        => db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.OdbcAssignments").SingleAsync();

    private static async Task<string> ReadDsnDestinationAsync(string connectionString)
    {
        await using var connection = OdbcConnectorTransport.CreateConnection(new Dictionary<string, string>
        {
            [OdbcConnectorTransport.ConnectionStringKey] = connectionString
        });
        await ExternalSqlCommand.OpenAsync(connection, default);
        var destination = OdbcConnectorTransport.ReadDestination(connection);
        Assert.NotEmpty(destination);
        return OdbcOperationDestination.Fingerprint(destination);
    }

    private sealed class OdbcTestSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => value?.StartsWith("fixture:", StringComparison.Ordinal) == true;
        public string Protect(string? plainText) => "fixture:" + plainText;
        public string Unprotect(string? protectedValue) => IsProtected(protectedValue) ? protectedValue![8..] : string.Empty;
    }

    private sealed class TemporaryOdbcDsn : IDisposable
    {
        private const string Driver = "ODBC Driver 17 for SQL Server";
        private readonly string _name = "SATX189_" + Guid.NewGuid().ToString("N")[..20];
        private readonly string _server;
        public string ConnectionString => $"DSN={_name};Trusted_Connection=Yes;TrustServerCertificate=Yes;";

        public TemporaryOdbcDsn(string server, string database)
        {
            _server = server;
            Configure(1, database);
        }

        public void Repoint(string database) => Configure(2, database);

        public void Dispose()
        {
            OdbcConnection.ReleaseObjectPool();
            Assert.True(SqlConfigDataSource(IntPtr.Zero, 3, Driver, $"DSN={_name}\0\0"), "No se pudo quitar el DSN temporal.");
        }

        private void Configure(ushort action, string database)
            => Assert.True(SqlConfigDataSource(IntPtr.Zero, action, Driver,
                $"DSN={_name}\0Server={_server}\0Database={database}\0Trusted_Connection=Yes\0\0"),
                "No se pudo configurar el DSN de usuario temporal.");

        [DllImport("odbccp32.dll", EntryPoint = "SQLConfigDataSourceW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SqlConfigDataSource(IntPtr parent, ushort action, string driver, string attributes);
    }
}

public sealed class LiveWindowsOdbcTheoryAttribute : TheoryAttribute
{
    public LiveWindowsOdbcTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess
            || Environment.GetEnvironmentVariable("SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS") != "1")
            Skip = "Requiere la prueba ODBC en Windows x64 con SQL Server y el controlador configurados.";
    }
}
