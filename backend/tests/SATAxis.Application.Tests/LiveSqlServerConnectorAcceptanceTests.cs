using System.Data;
using System.Data.Odbc;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class LiveSqlServerConnectorAcceptanceTests
{
    private const string RunVariable = "SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS";
    private const string ServerVariable = "SATAXIS_LIVE_SQL_SERVER";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task IsolatedObservationQueriesRoleAndPermissionWithoutChangingAccessOrFailedHistory()
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable) ?? "localhost";
        var databaseName = "SATAxisConnectorTest_" + Guid.NewGuid().ToString("N");
        EnsureSafeDatabaseName(databaseName);
        var master = BuildDatabaseConnectionString(server, "master");
        try
        {
            await CreateTestDatabaseAsync(master, databaseName);
            await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(BuildDatabaseConnectionString(server, databaseName), sql => sql
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
            await db.Database.MigrateAsync();
            await CreateRoleTableAsync(server, databaseName);
            var model = await CreateTechnicalRoleModelAsync(db, server, databaseName);
            var definition = new BusinessApplicationConnector { BusinessApplicationId = Assert.IsType<long>(model.Role.BusinessApplicationId),
                ConnectorId = model.Connector.Id };
            var relation = new AccountTechnicalConnection { AccountId = model.Account.Id, ConnectorId = model.Connector.Id, TechnicalConnectionId = model.TechnicalConnection.Id,
                ExternalAccountId = "SATX_TEST_USER", ExternalAccountIdType = "Username",
                ExternalScope = ConnectorAccountIdentification.From(model.Connector, Assert.IsType<long>(model.Role.BusinessApplicationId)).ExternalAccountScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            var permission = new TechnicalPermission { Code = "PERM-OBSERVATION", Name = "Permiso de consulta",
                Action = "SqlCustomCommand",
                BusinessApplicationId = Assert.IsType<long>(model.Role.BusinessApplicationId), ConnectorId = model.Connector.Id,
                TechnicalAccessResourceId = model.Role.TechnicalAccessResourceId!.Value, Status = "Active" };
            db.AddRange(definition, relation, permission);
            await db.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = model.Account.PersonId!.Value, AccountTechnicalConnectionId = relation.Id,
                BusinessApplicationConnectorId = definition.Id };
            db.AddRange(recipient, new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id,
                OperationType = TechnicalPermissionOperationTypes.Query, ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" });
                db.ConnectorOperationConfigurations.Add(new ConnectorOperationConfiguration { ConnectorId = model.Connector.Id,
                    OperationType = TechnicalPermissionOperationTypes.Query, ExecutionMode = TechnicalPermissionExecutionModes.Automatic });
            await db.SaveChangesAsync();
            var queue = new ExecutionQueueService(db);
            var observation = new AccessRemediationObservationService(db, queue, new NullAuditWriter());
            var impact = new AccessImpactService(db, null!, null!, new PassThroughSecretProtector());
            const string worker = "worker-observation";
            foreach (var usePermission in new[] { false, true })
            {
                var task = new AccessRemediationTask { TaskNumber = usePermission ? "OBS-PERMISO" : "OBS-ROL", Status = "Failed",
                    ErrorMessage = "Fallo histórico desconocido", ResultSummary = "{\"externalMutationStarted\":true}", IsDryRunOnly = false,
                    PersonId = model.Account.PersonId, AccountId = model.Account.Id, AccountTechnicalConnectionId = relation.Id,
                    ConnectorId = model.Connector.Id, BusinessApplicationId = Assert.IsType<long>(model.Role.BusinessApplicationId),
                    ApplicationConnectorAccountRecipientId = recipient.Id,
                    TechnicalRoleId = usePermission ? null : model.Role.Id, TechnicalPermissionId = usePermission ? permission.Id : null };
                db.AccessRemediationTasks.Add(task);
                await db.SaveChangesAsync();
                // Simular el estado durable dejado por un Worker que perdió la respuesta externa.
                // La consulta real SQL debe resolverlo sin repetir ni reescribir aquella ejecución.
                var original = new ExecutionQueueItem
                {
                    JobType = ExecutionQueueTypes.AccessRemediationExecution,
                    QueueName = ExecutionQueueNames.IamAccess,
                    EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                    Status = ExecutionQueueStatuses.Failed, Attempts = 1,
                    ErrorMessage = task.ErrorMessage, ResultJson = task.ResultSummary,
                    CorrelationId = Guid.NewGuid().ToString("N")
                };
                db.ExecutionQueueItems.Add(original);
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(original.PublicId));
                foreach (var state in new[] { "absent", "present", "error" })
                {
                    await ExecuteNonQueryAsync(server, databaseName, "DELETE FROM dbo.ApplicationUserRoles");
                    if (state != "absent")
                        await ExecuteNonQueryAsync(server, databaseName, "INSERT INTO dbo.ApplicationUserRoles(UserName, ApplicationCode, RoleCode, Status, UpdatedAt, UpdatedBy) VALUES(N'SATX_TEST_USER',N'APP-LIVE-SQL',N'SATX_TEST_ROLE',N'Active',SYSUTCDATETIME(),N'fixture')");
                    var configs = await db.ConnectorOperationConfigurations.ToListAsync();
                    foreach (var config in configs)
                        config.CommandTemplate = state == "error" ? "SELECT NoExiste FROM dbo.TablaInexistente"
                            : "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ApplicationUserRoles WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode AND Status=N'Active') THEN 1 ELSE 0 END AS bit)";
                    await db.SaveChangesAsync();
                    var queued = (await observation.QueueForExecutionAsync(original.PublicId, "Consulta aislada de aceptación"))!;
                    var item = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync(worker, TimeSpan.FromMinutes(2)));
                    Assert.Equal(queued.Id, item.Id);
                    Assert.Equal(original.Id, item.ParentExecutionQueueItemId);
                    Assert.Equal(original.CorrelationId, item.CorrelationId);
                    var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, observation: impact);
                    var context = new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new ObservationSqlRuntime());
                    AccessRemediationObservationResult result;
                    if (state == "error")
                    {
                        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() => handler.HandleAsync(context, default));
                        Assert.Equal("ACCESS_REMEDIATION_OBSERVATION_FAILED", failure.ErrorCode);
                        Assert.False(failure.Retryable);
                        result = JsonSerializer.Deserialize<AccessRemediationObservationResult>(failure.ResultJson,
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
                    }
                    else
                    {
                        result = Assert.IsType<AccessRemediationObservationResult>(await handler.HandleAsync(context, default));
                    }
                    Assert.Equal(state == "error" ? "Failed" : "Verified", result.Status);
                    Assert.Contains(state == "error" ? "no confirmó presencia ni ausencia" : state == "present" ? "presente" : "ausente", result.Message);
                    Assert.Equal(state == "absent" ? 0 : 1, await CountActiveRowsAsync(server, databaseName));
                    var evidence = await db.PlatformAccessChangeEvidence.Where(x => x.ExecutionQueueItemId == item.Id).ToListAsync();
                    Assert.NotEmpty(evidence);
                    Assert.All(evidence, entry =>
                    {
                        Assert.Equal("Query", entry.Operation);
                        Assert.Equal(task.Id, entry.AccessRemediationTaskId);
                        using var json = JsonDocument.Parse(entry.ResultJson);
                        Assert.False(json.RootElement.GetProperty("externalMutationPossible").GetBoolean());
                    });
                    await queue.CompleteOwnedByInternalIdAsync(item.Id, worker, new CompleteExecutionQueueItemRequest(
                        result.Status == "Verified", ResultJson: JsonSerializer.Serialize(result), Retryable: false)
                        { ExpectedAttempt = item.Attempts });
                    db.ChangeTracker.Clear();
                    task = await db.AccessRemediationTasks.SingleAsync(x => x.PublicId == task.PublicId);
                    original = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == original.PublicId);
                    Assert.Equal(ExecutionQueueStatuses.Failed, original.Status);
                    Assert.Equal(1, original.Attempts);
                    Assert.Equal(task.ErrorMessage, original.ErrorMessage);
                    Assert.Equal("{\"externalMutationStarted\":true}", original.ResultJson);
                    await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(original.PublicId));
                    Assert.Equal("Failed", task.Status);
                    Assert.Equal("Fallo histórico desconocido", task.ErrorMessage);
                    Assert.Equal("{\"externalMutationStarted\":true}", task.ResultSummary);
                    Assert.Null(task.VerifiedAt);
                    Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToListAsync());
                    Assert.Empty(await db.AccountTechnicalRoleAssignments.ToListAsync());
                    Assert.Empty(await db.AutomatedRemediationRuns.ToListAsync());
                }
            }
            Assert.Equal(2, await db.AccessRemediationTasks.CountAsync());
            Assert.Equal(8, await db.ExecutionQueueItems.CountAsync());
            Assert.Equal(6, await db.ExecutionQueueItems.CountAsync(x => x.JobType == ExecutionQueueTypes.AccessRemediationObservation));
            Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution && x.Status == ExecutionQueueStatuses.Failed));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await DropTestDatabaseAsync(master, databaseName);
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SqlServerExecutorRunsTheCompleteRoleLifecycleAndRollsBackFailedVerification()
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable);
        if (string.IsNullOrWhiteSpace(server)) server = "localhost";

        var databaseName = "SATAxisConnectorTest_" + Guid.NewGuid().ToString("N");
        EnsureSafeDatabaseName(databaseName);

        var masterConnectionString = new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = "master",
            IntegratedSecurity = true,
            Encrypt = false,
            TrustServerCertificate = true,
            ConnectTimeout = 10
        }.ConnectionString;

        try
        {
            await CreateTestDatabaseAsync(masterConnectionString, databaseName);
            await CreateRoleTableAsync(server, databaseName);

            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseInMemoryDatabase("live-sql-connector-" + Guid.NewGuid().ToString("N"))
                .Options;
            await using var db = new SataxisDbContext(options);
            var model = await CreateTechnicalRoleModelAsync(db, server, databaseName);
            var service = new AccessImpactService(db, null!, null!, new PassThroughSecretProtector());

            model.TechnicalConnection.ConfigurationJson = BuildTechnicalConnectionParameter(server, databaseName, validationAlwaysAbsent: true);
            await db.SaveChangesAsync();
            var mutationStarted = false;
            var failedGrant = await ExecuteSqlAsync(service, model, "Grant", "Present", () => mutationStarted = true);
            Assert.True(mutationStarted);
            Assert.False(ReadBoolean(failedGrant, "Verified"));
            Assert.Equal("VerificationFailed", ReadString(failedGrant, "Status"));
            Assert.Equal(0, await CountRowsAsync(server, databaseName));
            AssertEvidence(failedGrant, permissionPresent: false, transactionRolledBack: true);

            model.TechnicalConnection.ConfigurationJson = BuildTechnicalConnectionParameter(server, databaseName, validationAlwaysAbsent: false);
            await db.SaveChangesAsync();

            mutationStarted = false;
            var initialQuery = await ExecuteSqlAsync(service, model, "Query", "Absent", () => mutationStarted = true);
            Assert.False(mutationStarted);
            AssertSuccessful(initialQuery);
            AssertEvidence(initialQuery, permissionPresent: false, transactionRolledBack: false);

            var grant = await ExecuteSqlAsync(service, model, "Grant", "Present");
            AssertSuccessful(grant);
            Assert.Equal(1, await CountActiveRowsAsync(server, databaseName));
            AssertEvidence(grant, permissionPresent: true, transactionRolledBack: false);

            var verifyPresent = await ExecuteSqlAsync(service, model, "Verify", "Present");
            AssertSuccessful(verifyPresent);
            AssertEvidence(verifyPresent, permissionPresent: true, transactionRolledBack: false);

            var revoke = await ExecuteSqlAsync(service, model, "Revoke", "Absent");
            AssertSuccessful(revoke);
            Assert.Equal(0, await CountActiveRowsAsync(server, databaseName));
            AssertEvidence(revoke, permissionPresent: false, transactionRolledBack: false);

            mutationStarted = false;
            var alreadyAbsent = await ExecuteSqlAsync(service, model, "Revoke", "Absent", () => mutationStarted = true);
            Assert.True(ReadBoolean(alreadyAbsent, "Verified"), ReadString(alreadyAbsent, "Error"));
            Assert.Equal("Executed", ReadString(alreadyAbsent, "Status"));
            Assert.False(ReadBoolean(alreadyAbsent, "Executed"));
            Assert.False(mutationStarted);
            Assert.Equal(0, await CountActiveRowsAsync(server, databaseName));
            AssertEvidence(alreadyAbsent, permissionPresent: false, transactionRolledBack: false);

            var verifyAbsent = await ExecuteSqlAsync(service, model, "Verify", "Absent");
            AssertSuccessful(verifyAbsent);
            AssertEvidence(verifyAbsent, permissionPresent: false, transactionRolledBack: false);

            var rollback = await ExecuteSqlAsync(service, model, "Rollback", "Present");
            AssertSuccessful(rollback);
            Assert.Equal(1, await CountActiveRowsAsync(server, databaseName));
            AssertEvidence(rollback, permissionPresent: true, transactionRolledBack: false);
            await AssertPersistedPlatformEvidenceAsync(server, databaseName, model,
                ("Grant", (AccessImpactService.PlatformExecutionResult)failedGrant),
                ("Query", (AccessImpactService.PlatformExecutionResult)initialQuery),
                ("Revoke", (AccessImpactService.PlatformExecutionResult)alreadyAbsent),
                ("Verify", (AccessImpactService.PlatformExecutionResult)verifyAbsent),
                ("Revoke", AccessImpactService.PlatformExecutionResult.Success("Ausencia confirmada previamente") with
                {
                    Executed = false
                }));
        }
        finally
        {
            await DropTestDatabaseAsync(masterConnectionString, databaseName);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OdbcCustomCommandsVerifyChangesAndRollBackFailedVerification()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var sql = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        await CreateRoleTableAsync(sql.DataSource, sql.InitialCatalog);
        var model = await CreateTechnicalRoleModelAsync(db, sql.DataSource, sql.InitialCatalog);

        var odbcString = $"Driver={{ODBC Driver 17 for SQL Server}};Server={sql.DataSource};Database={sql.InitialCatalog};Trusted_Connection=Yes;TrustServerCertificate=Yes;";
        model.TechnicalConnection.Type = TechnicalConnectionTypes.GenericOdbc;
        model.TechnicalConnection.ConfigurationJson = "{}";
        db.Add(new TechnicalConnectionParameter
        {
            TechnicalConnectionId = model.TechnicalConnection.Id,
            Key = OdbcConnectorTransport.ConnectionStringKey,
            Value = odbcString,
            IsSensitive = true
        });
        var mechanism = CaptureMechanism() with { Kind = "SqlCustomCommand" };
        model.Connector.OperationalConfigurationJson = CaptureIdentityConfiguration(mechanism);
        model.Role.AccessMechanismId = mechanism.Id;
        var resource = await db.TechnicalAccessResources.SingleAsync(value => value.Id == model.Role.TechnicalAccessResourceId);
        resource.ExternalReferenceType = mechanism.Kind;
        await db.SaveChangesAsync();

        await using var connection = new OdbcConnection(odbcString);
        await connection.OpenAsync();
        var destination = OdbcConnectorTransport.ReadDestination(connection);
        Assert.NotEmpty(destination);
        await AssertOdbcParametersRoundTripAsync(connection);

        const string query = "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ApplicationUserRoles "
            + "WHERE UserName=@UserName AND RoleCode=@ResourceExternalReference AND ApplicationCode=@ApplicationCode) THEN 1 ELSE 0 END AS bit)";
        const string grant = "INSERT dbo.ApplicationUserRoles (UserName, ApplicationCode, RoleCode, Status) VALUES "
            + "(@UserName, @ApplicationCode, @ResourceExternalReference, N'Active')";
        const string revoke = "DELETE dbo.ApplicationUserRoles WHERE UserName=@UserName "
            + "AND ApplicationCode=@ApplicationCode AND RoleCode=@ResourceExternalReference";
        var command = new AccessImpactService.TechnicalAccessRuntimeCommand(0, model.Role.Code,
            "TechnicalRole", model.Role.Id, model.Connector.Id, query, grant, revoke, query, grant, "Automatic", 30, 0, "None");
        var snapshot = await OdbcOperationDestination.FreezeAsync(db, new PassThroughSecretProtector(), model.Connector,
            AccessImpactService.BuildEffectiveOperationSnapshot(command, "Grant"), default);
        var fingerprint = OdbcOperationDestination.ReadFingerprint(snapshot.Json);
        Assert.Equal(OdbcOperationDestination.Fingerprint(destination), fingerprint);
        Assert.DoesNotContain(odbcString, snapshot.Json);
        Assert.NotEqual(AccessImpactService.BuildEffectiveOperationSnapshot(command, "Grant").Hash, snapshot.Hash);
        var service = new AccessImpactService(db, null!, null!, new PassThroughSecretProtector());
        foreach (var (operation, unsafeCommand) in new[]
        {
            ("Query", command with { QueryCommandTemplate = grant }),
            ("Verify", command with { VerificationCommandTemplate = grant })
        })
        {
            var rejected = await ExecuteSqlAsync(service, model, operation, "Absent",
                effectiveCommand: unsafeCommand, odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
            Assert.False(ReadBoolean(rejected, "Verified"));
            Assert.Contains("sólo lectura", ReadString(rejected, "Error"));
            Assert.Equal(0, await CountRowsAsync(sql.DataSource, sql.InitialCatalog));
        }

        const string absentValue = "SELECT CAST(0 AS bit)";
        const string noRows = absentValue + " WHERE 1=0";
        foreach (var operation in new[] { "Query", "Verify" })
        {
            var absent = await ExecuteSqlAsync(service, model, operation, "Absent",
                effectiveCommand: command with { QueryCommandTemplate = absentValue, VerificationCommandTemplate = absentValue },
                odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
            AssertSuccessful(absent);
            AssertEvidence(absent, permissionPresent: false, transactionRolledBack: false);
            var withoutRow = await ExecuteSqlAsync(service, model, operation, "Absent",
                effectiveCommand: command with { QueryCommandTemplate = noRows, VerificationCommandTemplate = noRows },
                odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
            Assert.False(ReadBoolean(withoutRow, "Verified"));
        }
        Assert.Equal(0, await CountRowsAsync(sql.DataSource, sql.InitialCatalog));

        var failed = await ExecuteSqlAsync(service, model, "Grant", "Present",
            effectiveCommand: command with { VerificationCommandTemplate = "SELECT CAST(0 AS bit)" },
            odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
        Assert.Equal("VerificationFailed", ReadString(failed, "Status"));
        AssertEvidence(failed, permissionPresent: false, transactionRolledBack: true);
        Assert.Equal(0, await CountRowsAsync(sql.DataSource, sql.InitialCatalog));

        AssertSuccessful(await ExecuteSqlAsync(service, model, "Grant", "Present",
            effectiveCommand: command, odbcDestination: destination, odbcAuthorizedDestination: fingerprint));
        Assert.Equal(1, await CountActiveRowsAsync(sql.DataSource, sql.InitialCatalog));
        AssertSuccessful(await ExecuteSqlAsync(service, model, "Verify", "Present",
            effectiveCommand: command, odbcDestination: destination, odbcAuthorizedDestination: fingerprint));

        var repeated = await ExecuteSqlAsync(service, model, "Grant", "Present",
            effectiveCommand: command, odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
        Assert.True(ReadBoolean(repeated, "Verified"), ReadString(repeated, "Error"));
        Assert.False(ReadBoolean(repeated, "Executed"));
        AssertSuccessful(await ExecuteSqlAsync(service, model, "Revoke", "Absent",
            effectiveCommand: command, odbcDestination: destination, odbcAuthorizedDestination: fingerprint));
        Assert.Equal(0, await CountRowsAsync(sql.DataSource, sql.InitialCatalog));

        var rollbackWithoutState = await ExecuteSqlAsync(service, model, "Rollback", "",
            effectiveCommand: command, odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
        Assert.False(ReadBoolean(rollbackWithoutState, "Verified"));
        Assert.Contains("estado anterior", ReadString(rollbackWithoutState, "Error"));
        var rollbackWithoutCommand = await ExecuteSqlAsync(service, model, "Rollback", "Present",
            effectiveCommand: command with { RollbackCommandTemplate = string.Empty },
            odbcDestination: destination, odbcAuthorizedDestination: fingerprint);
        Assert.False(ReadBoolean(rollbackWithoutCommand, "Verified"));
        Assert.Equal(0, await CountRowsAsync(sql.DataSource, sql.InitialCatalog));

        AssertSuccessful(await ExecuteSqlAsync(service, model, "Rollback", "Present",
            effectiveCommand: command, odbcDestination: destination, odbcAuthorizedDestination: fingerprint));
        Assert.Equal(1, await CountActiveRowsAsync(sql.DataSource, sql.InitialCatalog));
    }

    private static async Task AssertOdbcParametersRoundTripAsync(OdbcConnection connection)
    {
        const string account = "0007-Ñ東京";
        const long number = 2147483648L;
        var timestamp = new DateTime(2026, 11, 16, 13, 45, 12);
        var identifier = Guid.NewGuid();
        ExternalSqlParameter[] parameters =
        [
            new("@Cuenta", SqlDbType.NVarChar, account, 32),
            new("@SinDato", SqlDbType.NVarChar, DBNull.Value, 32),
            new("@Numero", SqlDbType.BigInt, number),
            new("@Fecha", SqlDbType.DateTime2, timestamp),
            new("@Activo", SqlDbType.Bit, false),
            new("@Identificador", SqlDbType.UniqueIdentifier, identifier)
        ];
        await using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT CONVERT(nvarchar(32), @cuenta), CONVERT(nvarchar(32), @Cuenta),
                CONVERT(nvarchar(32), @SinDato), CONVERT(bigint, @Numero),
                CONVERT(datetime2, @Fecha), CONVERT(bit, @Activo), CONVERT(uniqueidentifier, @Identificador),
                N'@DatoDesconocido ?' /* @Comentario ? */
            """;
        OdbcConnectorTransport.Bind(query, parameters);
        Assert.Equal(7, query.Parameters.Count);
        await using var result = await query.ExecuteReaderAsync();
        Assert.True(await result.ReadAsync());
        Assert.Equal(account, result.GetString(0));
        Assert.Equal(account, result.GetString(1));
        Assert.True(result.IsDBNull(2));
        Assert.Equal(number, result.GetInt64(3));
        Assert.Equal(timestamp, result.GetDateTime(4));
        Assert.False(result.GetBoolean(5));
        Assert.Equal(identifier, result.GetGuid(6));
        Assert.Equal("@DatoDesconocido ?", result.GetString(7));
        Assert.False(await result.ReadAsync());

        foreach (var invalid in new[] { "SELECT @DatoDesconocido", "SELECT ?" })
        {
            await using var invalidCommand = connection.CreateCommand();
            invalidCommand.CommandText = invalid;
            Assert.Throws<InvalidOperationException>(() => OdbcConnectorTransport.Bind(invalidCommand, parameters));
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SqlServerProductionCaptureLinksOneObservedAccessToOneTechnicalRole()
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable);
        if (string.IsNullOrWhiteSpace(server)) server = "localhost";

        var databaseName = "SATAxisConnectorTest_" + Guid.NewGuid().ToString("N");
        EnsureSafeDatabaseName(databaseName);
        var masterConnectionString = BuildDatabaseConnectionString(server, "master");

        try
        {
            await CreateTestDatabaseAsync(masterConnectionString, databaseName);
            await CreateAccessAssignmentTableAsync(server, databaseName);

            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            await using var db = fixture.CreateContext();
            var model = await CreateTechnicalRoleHierarchyModelAsync(db, server, databaseName);
            var service = CreateConnectorCaptureService(db);

            var exactRun = await service.CaptureAsync(
                model.Connector.PublicId,
                new RunConnectorRequest(false, "Prueba SQL jerárquica"));

            Assert.NotNull(exactRun);
            Assert.Equal(ConnectorRunStatuses.Completed, exactRun!.Status);
            Assert.Equal(1, exactRun.RecordsRead);
            Assert.Equal(2, exactRun.RecordsNormalized);
            Assert.Equal(1, exactRun.AccountCount);
            Assert.Equal(1, exactRun.AssignmentCount);
            Assert.Equal(1, exactRun.TechnicalAccessCount);
            Assert.Empty(await db.AccessDeviations.ToListAsync());
            var exactRunEntity = await db.ConnectorRuns.SingleAsync(x => x.RunNumber == exactRun.RunNumber);
            Assert.DoesNotContain(await db.ConnectorSyncWarnings.Where(x => x.ConnectorRunId == exactRunEntity.Id).ToListAsync(),
                warning => warning.Code == ConnectorCaptureWarningCodes.IncompleteCoverage);
            Assert.Single(await db.DetectedAccounts.Where(x => x.ConnectorRunId == exactRunEntity.Id).ToListAsync());

            var assignments = await db.AccountTechnicalRoleAssignments
                .Where(x => x.AccountId == model.Account.Id)
                .ToListAsync();
            var directAssignment = Assert.Single(assignments);
            Assert.Equal(model.Roles["G2"].Id, directAssignment.TechnicalRoleId);
            Assert.Empty(await db.AccountTechnicalPermissionAssignments
                .Where(x => x.AccountId == model.Account.Id)
                .ToListAsync());

            var resolver = new TechnicalRoleExecutionResolver();
            var rolePermissions = await db.TechnicalRolePermissions.ToListAsync();
            var compositions = await db.TechnicalRoleCompositions.ToListAsync();
            var containerResolution = resolver.Resolve(
                [model.Roles["CONTAINER"].Id],
                "Query",
                model.Roles.Values,
                model.Permissions.Values,
                rolePermissions,
                compositions,
                Array.Empty<TechnicalRoleOperation>());
            var sharedCapability = Assert.Single(containerResolution.EffectiveCapabilities);
            Assert.Equal(model.Permissions["PERM-SHARED"].Id, sharedCapability.TechnicalPermissionId);
            Assert.Equal(2, sharedCapability.Paths.Count);

            var inheritedResolution = resolver.Resolve(
                [model.Roles["G1"].Id],
                "Query",
                model.Roles.Values,
                model.Permissions.Values,
                rolePermissions,
                compositions,
                Array.Empty<TechnicalRoleOperation>());
            Assert.Contains(inheritedResolution.EffectiveCapabilities,
                capability => capability.TechnicalPermissionId == model.Permissions["PERM-PARENT"].Id);

            var detectedAccess = Assert.Single(await db.DetectedTechnicalAccesses
                .Where(x => x.ConnectorRunId == exactRunEntity.Id)
                .ToListAsync());
            Assert.Equal(model.Roles["G2"].Id, detectedAccess.TechnicalRoleId);
            Assert.Null(detectedAccess.TechnicalPermissionId);

            await ExecuteNonQueryAsync(server, databaseName, """
                INSERT dbo.ApplicationUserRoles(UserName, ApplicationCode, RoleCode, Status)
                VALUES (N'SATX_TEST_USER', N'APP-LIVE-SQL', N'G1', N'Active');
                """);
            var multipleAssignmentRun = await service.CaptureAsync(
                model.Connector.PublicId,
                new RunConnectorRequest(false, "Prueba SQL con varias asignaciones por cuenta"));
            Assert.NotNull(multipleAssignmentRun);
            Assert.Equal(2, multipleAssignmentRun!.RecordsRead);
            Assert.Equal(3, multipleAssignmentRun.RecordsNormalized);
            Assert.Equal(1, multipleAssignmentRun.AccountCount);
            Assert.Equal(2, multipleAssignmentRun.AssignmentCount);
            Assert.Equal(2, multipleAssignmentRun.TechnicalAccessCount);
            var multipleAssignmentRunEntity = await db.ConnectorRuns.SingleAsync(
                x => x.RunNumber == multipleAssignmentRun.RunNumber);
            Assert.Single(await db.DetectedAccounts
                .Where(x => x.ConnectorRunId == multipleAssignmentRunEntity.Id)
                .ToListAsync());
            Assert.Equal(2, await db.DetectedTechnicalAccesses
                .CountAsync(x => x.ConnectorRunId == multipleAssignmentRunEntity.Id));

            // La ambigüedad pertenece a los destinos lógicos que comparten un recurso;
            // el esquema SQL no permite duplicar su identidad física.
            var sharedResourceId = Assert.IsType<long>(model.Roles["G2"].TechnicalAccessResourceId);
            var overlappingPermission = new TechnicalPermission
            {
                Code = "PERM-G2-OVERLAP",
                Name = "Permiso superpuesto con G2",
                BusinessApplicationId = Assert.IsType<long>(model.Roles["G2"].BusinessApplicationId),
                ConnectorId = model.Connector.Id,
                AccessMechanismId = model.Roles["G2"].AccessMechanismId,
                TechnicalAccessResourceId = sharedResourceId,
                Action = "SqlEntitlementTable",
                Criticality = "High"
            };
            db.TechnicalPermissions.Add(overlappingPermission);
            await db.SaveChangesAsync();

            var ambiguousTarget = await service.CaptureAsync(
                model.Connector.PublicId,
                new RunConnectorRequest(false, "Prueba SQL de destino técnico ambiguo"));
            Assert.NotNull(ambiguousTarget);
            var ambiguousTargetRun = await db.ConnectorRuns.SingleAsync(x => x.RunNumber == ambiguousTarget!.RunNumber);
            var sharedObservations = await db.DetectedTechnicalAccesses.Where(x => x.ConnectorRunId == ambiguousTargetRun.Id).ToListAsync();
            Assert.Contains(sharedObservations, x => x.TechnicalRoleId == model.Roles["G2"].Id);
            Assert.Contains(sharedObservations, x => x.TechnicalPermissionId == overlappingPermission.Id);
            Assert.DoesNotContain(sharedObservations, x => x.Source == "SQLAmbiguous");
            overlappingPermission.IsDeleted = true;
            await db.SaveChangesAsync();

            db.TechnicalRoles.Add(new TechnicalRole
            {
                Code = "G2-DUPLICATE",
                Name = "Rol interno duplicado para G2",
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                Action = "SqlEntitlementTable",
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                BusinessApplicationId = Assert.IsType<long>(model.Roles["G2"].BusinessApplicationId),
                ConnectorId = model.Connector.Id,
                AccessMechanismId = model.Roles["G2"].AccessMechanismId,
                TechnicalAccessResourceId = sharedResourceId,
                Status = "Active"
            });
            await db.SaveChangesAsync();

            var ambiguousCorrelation = await service.CaptureAsync(
                model.Connector.PublicId,
                new RunConnectorRequest(false, "Prueba SQL de correlación ambigua"));
            Assert.NotNull(ambiguousCorrelation);
            var ambiguousCorrelationRun = await db.ConnectorRuns.SingleAsync(x => x.RunNumber == ambiguousCorrelation!.RunNumber);
            Assert.Contains(await db.DetectedTechnicalAccesses.Where(x => x.ConnectorRunId == ambiguousCorrelationRun.Id).ToListAsync(),
                x => x.Source == "SQLAmbiguous" && x.TechnicalRoleId is null && x.TechnicalPermissionId is null);
        }
        finally
        {
            await DropTestDatabaseAsync(masterConnectionString, databaseName);
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task TwoSqlRepositoriesResolveTheSamePermissionCodeWithoutApplicationCode()
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable) ?? "localhost";
        var databaseNames = new[]
        {
            "SATAxisConnectorTest_" + Guid.NewGuid().ToString("N"),
            "SATAxisConnectorTest_" + Guid.NewGuid().ToString("N")
        };
        var master = BuildDatabaseConnectionString(server, "master");
        var created = new List<string>();
        try
        {
            foreach (var databaseName in databaseNames)
            {
                EnsureSafeDatabaseName(databaseName);
                await CreateTestDatabaseAsync(master, databaseName);
                created.Add(databaseName);
                await CreateAccessAssignmentTableAsync(server, databaseName);
                await ExecuteNonQueryAsync(server, databaseName,
                    "DELETE FROM dbo.ApplicationUserRoles; INSERT dbo.ApplicationUserRoles(UserName, ApplicationCode, RoleCode, Status) VALUES (N'SATX_TEST_USER', N'EXTERNAL', N'1', N'Active');");
            }

            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            await using var db = fixture.CreateContext();
            var platform = new TechnicalPlatform { Code = "SQL-SHARED", Name = "SQL Server", Status = "Active" };
            db.Add(platform);
            await db.SaveChangesAsync();
            var expectedPermissions = new List<TechnicalPermission>();
            var connectors = new List<Connector>();
            var accounts = new List<Account>();
            for (var index = 0; index < databaseNames.Length; index++)
            {
                var mechanism = CaptureMechanism();
                var application = new BusinessApplication
                {
                    Code = "APP-" + index, Name = "Aplicación " + index, Status = "Active"
                };
                var person = new Person
                {
                    EmployeeNumber = "SQL-" + index, FirstName = "Persona", LastName = "SQL " + index,
                    EmploymentStatus = "Active"
                };
                db.AddRange(application, person);
                await db.SaveChangesAsync();
                var connection = new TechnicalConnection
                {
                    Code = "SQL-DB-" + index, Name = "Base " + index, Type = TechnicalConnectionTypes.SqlServer,
                    TechnicalPlatformId = platform.Id, Status = "Active",
                    ConfigurationJson = BuildAccessCaptureConfiguration(server, databaseNames[index])
                };
                db.Add(connection);
                await db.SaveChangesAsync();
                var connector = new Connector
                {
                    Code = "SQL-CAPTURE-" + index, Name = "Captura " + index,
                    TechnicalConnectionId = connection.Id, Status = "Active",
                    OperationalConfigurationJson = CaptureIdentityConfiguration(mechanism, "NO_ATRIBUIR_DESDE_CONFIGURACION")
                };
                var account = new Account
                {
                    PersonId = person.Id, TechnicalPlatformId = platform.Id,
                    Username = "SATX_TEST_USER", NormalizedUsername = "SATX_TEST_USER", Status = "Active"
                };
                db.AddRange(connector, account);
                await db.SaveChangesAsync();
                var applicationConnector = new BusinessApplicationConnector
                {
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id
                };
                var accountConnection = new AccountTechnicalConnection
                {
                    AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id,
                    ExternalAccountId = account.Username, ExternalAccountIdType = "ExternalId",
                    ExternalScope = ConnectorAccountIdentification.From(connector, application.Id).ExternalAccountScope,
                    ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
                };
                db.AddRange(applicationConnector, accountConnection);
                await db.SaveChangesAsync();
                db.Add(new ApplicationConnectorAccountRecipient
                {
                    PersonId = person.Id, BusinessApplicationConnectorId = applicationConnector.Id,
                    AccountTechnicalConnectionId = accountConnection.Id, Status = "Active"
                });
                var resource = new TechnicalAccessResource
                {
                    Code = "RESOURCE-" + index,
                    TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id,
                    ExternalReference = "1", ExternalReferenceType = "SqlEntitlementTable",
                    ExternalScope = string.Empty
                };
                db.Add(resource);
                await db.SaveChangesAsync();
                var permission = new TechnicalPermission
                {
                    Code = "PERMISSION-" + index, Name = "Permiso " + index,
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id, AccessMechanismId = mechanism.Id,
                    Action = "SqlEntitlementTable",
                    TechnicalAccessResourceId = resource.Id, Status = "Active"
                };
                db.Add(permission);
                await db.SaveChangesAsync();
                expectedPermissions.Add(permission);
                connectors.Add(connector);
                accounts.Add(account);
            }

            var capture = CreateConnectorCaptureService(db);
            for (var index = 0; index < connectors.Count; index++)
            {
                var result = await capture.CaptureAsync(connectors[index].PublicId,
                    new RunConnectorRequest(false, "Prueba de bases SQL separadas"));
                Assert.NotNull(result);
                var run = await db.ConnectorRuns.SingleAsync(x => x.RunNumber == result!.RunNumber);
                var observed = Assert.Single(await db.DetectedTechnicalAccesses
                    .Where(x => x.ConnectorRunId == run.Id).ToListAsync());
                Assert.Equal(expectedPermissions[index].Id, observed.TechnicalPermissionId);
                Assert.Equal(expectedPermissions[index].BusinessApplicationId, observed.BusinessApplicationId);
                Assert.Equal(accounts[index].Id, observed.AccountId);
                Assert.DoesNotContain(await db.AccountTechnicalPermissionAssignments
                    .Where(x => x.AccountId == accounts[index].Id).ToListAsync(),
                    x => x.TechnicalPermissionId != expectedPermissions[index].Id);
            }

            var sharedResource = await db.TechnicalAccessResources.SingleAsync(x =>
                x.Id == expectedPermissions[0].TechnicalAccessResourceId);
            sharedResource.BusinessApplicationId = null;
            var otherApplication = new BusinessApplication
            {
                Code = "APP-SHARED", Name = "Aplicación que comparte el recurso", Status = "Active"
            };
            db.Add(otherApplication);
            await db.SaveChangesAsync();
            db.AddRange(
                new BusinessApplicationConnector
                {
                    BusinessApplicationId = otherApplication.Id, ConnectorId = connectors[0].Id
                },
                new TechnicalPermission
                {
                    Code = "PERMISSION-SHARED", Name = "Permiso sobre recurso compartido",
                    BusinessApplicationId = otherApplication.Id, ConnectorId = connectors[0].Id,
                    AccessMechanismId = expectedPermissions[0].AccessMechanismId, Action = "SqlEntitlementTable",
                    TechnicalAccessResourceId = sharedResource.Id, Status = "Active"
                });
            await db.SaveChangesAsync();

            var ambiguous = await capture.CaptureAsync(connectors[0].PublicId,
                new RunConnectorRequest(false, "Recurso compartido sin identidad de acción"));
            Assert.NotNull(ambiguous);
            var ambiguousRun = await db.ConnectorRuns.SingleAsync(x => x.RunNumber == ambiguous!.RunNumber);
            var ambiguousAccess = Assert.Single(await db.DetectedTechnicalAccesses
                .Where(x => x.ConnectorRunId == ambiguousRun.Id).ToListAsync());
            Assert.Equal("SQLAmbiguous", ambiguousAccess.Source);
            Assert.Null(ambiguousAccess.BusinessApplicationId);
            Assert.Null(ambiguousAccess.TechnicalPermissionId);
        }
        finally
        {
            foreach (var databaseName in created)
                await DropTestDatabaseAsync(master, databaseName);
        }
    }

    private static async Task AssertPersistedPlatformEvidenceAsync(
        string server,
        string databaseName,
        LiveSqlRoleModel model,
        params (string Operation, AccessImpactService.PlatformExecutionResult Result)[] results)
    {
        // Tabla aislada sin relaciones de negocio: prueba el INSERT real, no modifica SATAxis instalada.
        await ExecuteNonQueryAsync(server, databaseName, """
            EXEC(N'CREATE SCHEMA sataxis');
            CREATE TABLE sataxis.PlatformAccessChangeEvidence (
                Id bigint IDENTITY PRIMARY KEY, ExecutionQueueItemId bigint NULL,
                AccessRemediationTaskId bigint NULL, ConnectorId bigint NULL, PersonId bigint NULL,
                AccountId bigint NULL, TechnicalRoleId bigint NULL, TechnicalPermissionId bigint NULL,
                Operation nvarchar(100), PlatformType nvarchar(100), Target nvarchar(max),
                CommandHash nvarchar(128), RequestJson nvarchar(max), ResultJson nvarchar(max),
                VerificationJson nvarchar(max), Status nvarchar(100), StartedAt datetimeoffset NOT NULL,
                FinishedAt datetimeoffset NULL, Error nvarchar(max), IsDeleted bit NOT NULL
            );
            """);
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(BuildDatabaseConnectionString(server, databaseName)).Options;
        await using var db = new SataxisDbContext(options);
        var service = new AccessImpactService(db, null!, null!, new PassThroughSecretProtector());
        var untouched = new TechnicalPlatform { Code = "SIN_GUARDAR", Name = "Cambio ajeno a la evidencia" };
        db.TechnicalPlatforms.Add(untouched);
        var queueContext = new ExecutionQueueEvidenceContext(42, Guid.NewGuid(), 3, "correlación de prueba");
        var person = new Person { Id = 333 };
        var payload = new Dictionary<string, string>
        {
            ["correlationId"] = "tarea de prueba",
            ["password"] = "secreto-exclusivo-de-prueba"
        };
        var writer = typeof(AccessImpactService).GetMethod("WritePlatformEvidenceAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Task.Delay(25);
        var persistenceStartedAt = DateTimeOffset.UtcNow;
        foreach (var (operation, result) in results)
        {
            await (Task)writer.Invoke(service,
                [person, model.Account, model.Role, null, model.Connector, null, operation,
                    payload, "comando secreto-exclusivo-de-prueba", result, 55L, CancellationToken.None, queueContext])!;
        }
        await (Task)writer.Invoke(service,
            [person, model.Account, model.Role, null, model.Connector, null, results[0].Operation,
                payload, "", results[0].Result with { EvidenceRecorded = true }, 55L, CancellationToken.None, queueContext])!;
        Assert.Equal(EntityState.Added, db.Entry(untouched).State);

        await using var connection = new SqlConnection(BuildDatabaseConnectionString(server, databaseName));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ExecutionQueueItemId, AccessRemediationTaskId, StartedAt, FinishedAt, ResultJson, RequestJson FROM sataxis.PlatformAccessChangeEvidence ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync();
        var row = 0;
        while (await reader.ReadAsync())
        {
            Assert.True(row < results.Length, "Se duplicó una evidencia ya conservada.");
            var result = results[row++].Result;
            Assert.Equal(42L, reader.GetInt64(0));
            Assert.Equal(55L, reader.GetInt64(1));
            Assert.Equal(result.StartedAt, reader.GetFieldValue<DateTimeOffset>(2));
            Assert.True(reader.GetFieldValue<DateTimeOffset>(2) < persistenceStartedAt);
            if (result.FinishedAt.HasValue)
                Assert.Equal(result.FinishedAt.Value, reader.GetFieldValue<DateTimeOffset>(3));
            else
                Assert.True(reader.IsDBNull(3));
            using var json = JsonDocument.Parse(reader.GetString(4));
            var root = json.RootElement;
            Assert.Equal(queueContext.QueueItemId, root.GetProperty("executionQueueItemId").GetGuid());
            Assert.Equal(3, root.GetProperty("queueAttempt").GetInt32());
            Assert.Equal(result.Activity, root.GetProperty("activity").GetString());
            Assert.Equal(result.ExternalMutationPossible, root.GetProperty("externalMutationPossible").GetBoolean());
            if (result.OperationAttempt.HasValue)
                Assert.Equal(result.OperationAttempt.Value, root.GetProperty("operationAttempt").GetInt32());
            else
                Assert.Equal(JsonValueKind.Null, root.GetProperty("operationAttempt").ValueKind);
            Assert.DoesNotContain("secreto-exclusivo-de-prueba", reader.GetString(5), StringComparison.Ordinal);
        }
        Assert.Equal(results.Length, row);
        Assert.True(results[0].Result.ExternalMutationPossible);
        Assert.Equal("Consulta", results[1].Result.Activity);
        Assert.False(results[1].Result.ExternalMutationPossible);
        Assert.Equal("Sin cambio; estado ya satisfecho", results[2].Result.Activity);
        Assert.False(results[2].Result.ExternalMutationPossible);
        Assert.Equal("Verificación", results[3].Result.Activity);
    }

    private static async Task<LiveSqlRoleModel> CreateTechnicalRoleModelAsync(
        SataxisDbContext db,
        string server,
        string databaseName
    )
    {
        var platform = new TechnicalPlatform
        {
            Code = "PLT-LIVE-SQL",
            Name = "Plataforma SQL de aceptación",
            Type = TechnicalConnectionTypes.SqlServer,
            Status = "Active",
        };
        var application = new BusinessApplication
        {
            Code = "APP-LIVE-SQL",
            Name = "Aplicación SQL de aceptación",
            Status = "Active"
        };
        var person = new Person
        {
            EmployeeNumber = "LIVE-SQL-USER",
            FirstName = "Usuario",
            LastName = "SQL",
            EmploymentStatus = "Active"
        };
        db.AddRange(platform, application, person);
        await db.SaveChangesAsync();

        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CON-LIVE-SQL",
            Name = "Conexión SQL de aceptación",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active",
            ConfigurationJson = BuildTechnicalConnectionParameter(server, databaseName, validationAlwaysAbsent: false)
        };
        db.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CON-LIVE-SQL",
            Name = "Conector SQL de aceptación",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active",
            SupportsRemediation = true
        };
        var resource = new TechnicalAccessResource
        {
            Code = "RES-LIVE-SQL",
            TechnicalConnectionId = technicalConnection.Id,
            BusinessApplicationId = application.Id,
            ResourceType = TechnicalAccessResourceTypes.PlatformRole,
            ExternalReference = "SATX_TEST_ROLE",
            ExternalReferenceType = "SqlRoleCode",
            ExternalScope = string.Empty
        };
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "SATX_TEST_USER",
            NormalizedUsername = "SATX_TEST_USER",
            AccountType = "User",
            Status = "Active",
            Source = "LiveConnectorAcceptance"
        };
        db.AddRange(connector, resource, account);
        await db.SaveChangesAsync();

        var role = new TechnicalRole
        {
            Code = "ROLE-LIVE-SQL",
            Name = "Rol técnico SQL de aceptación",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            Action = "SqlCustomCommand",
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Status = "Active"
        };
        db.TechnicalRoles.Add(role);
        await db.SaveChangesAsync();

        return new LiveSqlRoleModel(technicalConnection, connector, account, role);
    }

    private static async Task<LiveSqlHierarchyModel> CreateTechnicalRoleHierarchyModelAsync(
        SataxisDbContext db,
        string server,
        string databaseName
    )
    {
        var platform = new TechnicalPlatform
        {
            Code = "PLT-LIVE-SQL-HIERARCHY",
            Name = "Plataforma SQL jerárquica de aceptación",
            Type = TechnicalConnectionTypes.SqlServer,
            Status = "Active",
        };
        var application = new BusinessApplication
        {
            Code = "APP-LIVE-SQL",
            Name = "Aplicación SQL jerárquica de aceptación",
            Status = "Active"
        };
        var person = new Person
        {
            EmployeeNumber = "LIVE-SQL-HIERARCHY",
            FirstName = "Usuario",
            LastName = "SQL",
            EmploymentStatus = "Active"
        };
        db.AddRange(platform, application, person);
        await db.SaveChangesAsync();

        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CON-LIVE-SQL-HIERARCHY",
            Name = "Conexión SQL jerárquica de aceptación",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active",
            ConfigurationJson = BuildAccessCaptureConfiguration(server, databaseName)
        };
        db.Add(technicalConnection);
        await db.SaveChangesAsync();
        var mechanism = CaptureMechanism();
        var connector = new Connector
        {
            Code = "CON-LIVE-SQL-HIERARCHY",
            Name = "Conector SQL jerárquico de aceptación",
            TechnicalConnectionId = technicalConnection.Id,
            OperationalConfigurationJson = CaptureIdentityConfiguration(mechanism),
            Status = "Active",
            SupportsRemediation = true
        };
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "SATX_TEST_USER",
            NormalizedUsername = "SATX_TEST_USER",
            AccountType = "User",
            Status = "Active",
            Source = "LiveConnectorAcceptance"
        };
        db.AddRange(connector, account);
        await db.SaveChangesAsync();
        var applicationConnector = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        var accountTechnicalConnection = new AccountTechnicalConnection
        {
            AccountId = account.Id,
            TechnicalConnectionId = technicalConnection.Id,
            ConnectorId = connector.Id,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution
        };
        db.AddRange(applicationConnector, accountTechnicalConnection);
        await db.SaveChangesAsync();
        db.ApplicationConnectorAccountRecipients.Add(new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id,
            BusinessApplicationConnectorId = applicationConnector.Id,
            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
            Status = "Active"
        });
        await db.SaveChangesAsync();

        var roles = new Dictionary<string, TechnicalRole>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in new[] { "PARENT", "G1", "CONTAINER", "G2", "G3", "SHARED", "EMPTY" })
        {
            var resource = new TechnicalAccessResource
            {
                Code = $"RES-LIVE-SQL-{code}",
                TechnicalConnectionId = technicalConnection.Id,
                BusinessApplicationId = application.Id,
                ResourceType = TechnicalAccessResourceTypes.PlatformRole,
                ExternalReference = code,
                ExternalReferenceType = "SqlEntitlementTable",
                ExternalScope = string.Empty
            };
            db.TechnicalAccessResources.Add(resource);
            await db.SaveChangesAsync();
            var role = new TechnicalRole
            {
                Code = code,
                Name = $"Rol técnico SQL {code}",
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                Action = "SqlEntitlementTable",
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
                AccessMechanismId = mechanism.Id,
                TechnicalAccessResourceId = resource.Id,
                Status = "Active"
            };
            db.TechnicalRoles.Add(role);
            roles.Add(code, role);
        }
        await db.SaveChangesAsync();

        db.TechnicalRoleCompositions.AddRange(
            CreateComposition(roles["G1"], roles["PARENT"]),
            CreateComposition(roles["CONTAINER"], roles["G2"]),
            CreateComposition(roles["CONTAINER"], roles["G3"]),
            CreateComposition(roles["G2"], roles["SHARED"]),
            CreateComposition(roles["G3"], roles["SHARED"]));
        await db.SaveChangesAsync();

        var permissions = new Dictionary<string, TechnicalPermission>(StringComparer.OrdinalIgnoreCase);
        foreach (var (permissionCode, roleCode) in new[]
                 {
                     ("PERM-PARENT", "PARENT"),
                     ("PERM-SHARED", "SHARED")
                 })
        {
            var resource = new TechnicalAccessResource
            {
                Code = $"RES-LIVE-SQL-{permissionCode}",
                TechnicalConnectionId = technicalConnection.Id,
                BusinessApplicationId = application.Id,
                ResourceType = TechnicalAccessResourceTypes.Object,
                ExternalReference = permissionCode,
                ExternalReferenceType = "SqlEntitlementTable",
                ExternalScope = string.Empty
            };
            db.TechnicalAccessResources.Add(resource);
            await db.SaveChangesAsync();
            var permission = new TechnicalPermission
            {
                Code = permissionCode,
                Name = $"Permiso técnico {permissionCode}",
                TechnicalAccessResourceId = resource.Id,
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable",
                Status = "Active"
            };
            db.TechnicalPermissions.Add(permission);
            await db.SaveChangesAsync();
            db.TechnicalRolePermissions.Add(new TechnicalRolePermission
            {
                TechnicalRoleId = roles[roleCode].Id,
                TechnicalPermissionId = permission.Id
            });
            permissions.Add(permissionCode, permission);
        }
        await db.SaveChangesAsync();

        return new LiveSqlHierarchyModel(connector, account, roles, permissions);
    }

    private static TechnicalRoleComposition CreateComposition(
        TechnicalRole receiving,
        TechnicalRole contributing
    )
    {
        return new()
        {
            ReceivingTechnicalRoleId = receiving.Id,
            ContributingTechnicalRoleId = contributing.Id
        };
    }

    private static ConnectorCaptureService CreateConnectorCaptureService(SataxisDbContext db)
    {
        return new(
            db,
            new ExternalSqlReadService(),
            new PassThroughSecretProtector(),
            new NullAuditWriter(),
            NullLogger<ConnectorCaptureService>.Instance,
            accessImpact: new AccessImpactService(db, new NullAuditWriter(), null!, new PassThroughSecretProtector()));
    }

    private static string BuildTechnicalConnectionParameter(
        string server,
        string databaseName,
        bool validationAlwaysAbsent
    )
    {
        var validationSql = validationAlwaysAbsent
            ? "SELECT CAST(0 AS bit)"
            : "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ApplicationUserRoles WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode AND Status=N'Active') THEN 1 ELSE 0 END AS bit)";
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["sqlServer"] = server,
            ["sqlDatabase"] = databaseName,
            ["sqlIntegratedSecurity"] = true,
            ["sqlEncrypt"] = false,
            ["sqlTrustServerCertificate"] = true,
            ["applicationCode"] = "APP-LIVE-SQL",
            ["queryCommandTemplate"] = validationSql,
            ["grantCommandTemplate"] = "MERGE dbo.ApplicationUserRoles AS T USING (SELECT @UserName AS UserName, @ApplicationCode AS ApplicationCode, @RoleCode AS RoleCode) AS S ON T.UserName=S.UserName AND T.ApplicationCode=S.ApplicationCode AND T.RoleCode=S.RoleCode WHEN MATCHED THEN UPDATE SET Status=N'Active', UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UpdatedBy WHEN NOT MATCHED THEN INSERT(UserName,ApplicationCode,RoleCode,Status,UpdatedAt,UpdatedBy) VALUES(S.UserName,S.ApplicationCode,S.RoleCode,N'Active',SYSUTCDATETIME(),@UpdatedBy);",
            ["revokeCommandTemplate"] = "UPDATE dbo.ApplicationUserRoles SET Status=N'Revoked', UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UpdatedBy WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode",
            ["verificationCommandTemplate"] = validationSql,
            ["rollbackCommandTemplate"] = "UPDATE dbo.ApplicationUserRoles SET Status=N'Active', UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UpdatedBy WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode",
            ["sqlCapturePreviousState"] = false
        });
    }

    private static ConnectorAccessMechanismConfiguration CaptureMechanism() => new()
    {
        Id = Guid.NewGuid(), Name = "Tabla de accesos", Kind = "SqlEntitlementTable", Schema = "dbo",
        Table = "ApplicationUserRoles", AccountColumn = "UserName", AccessColumn = "RoleCode",
        AccessQuery = "SELECT UserName, UserName AS ExternalAccountId, RoleCode AS AccessCode FROM dbo.ApplicationUserRoles WHERE Status=N'Active'",
        ScopedAccessQuery = "SELECT UserName, UserName AS ExternalAccountId, RoleCode AS AccessCode FROM dbo.ApplicationUserRoles WHERE Status=N'Active' AND UserName IN ({{SATAxisExternalAccountIdParameters}})"
    };

    private static string CaptureIdentityConfiguration(ConnectorAccessMechanismConfiguration mechanism, string applicationCode = "") => JsonSerializer.Serialize(new
    {
        applicationCode,
        accountSource = "Custom",
        mechanisms = new[] { mechanism },
        lookupByNameCommandTemplate = "SELECT TOP (2) UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.ApplicationUserRoles WHERE UserName=@UserName GROUP BY UserName;",
        lookupByExternalIdCommandTemplate = "SELECT TOP (2) UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.ApplicationUserRoles WHERE UserName=@ExternalAccountId GROUP BY UserName;"
    });

    private static string BuildAccessCaptureConfiguration(
        string server,
        string databaseName
    )
    {
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["sqlServer"] = server,
            ["sqlDatabase"] = databaseName,
            ["sqlIntegratedSecurity"] = true,
            ["sqlEncrypt"] = false,
            ["sqlTrustServerCertificate"] = true,
        });
    }

    private static async Task<object> ExecuteSqlAsync(
        AccessImpactService service,
        LiveSqlRoleModel model,
        string operation,
        string expectedPermissionState,
        Action? onExternalMutation = null,
        AccessImpactService.TechnicalAccessRuntimeCommand? effectiveCommand = null,
        string? odbcDestination = null,
        string? odbcAuthorizedDestination = null
    )
    {
        var method = typeof(AccessImpactService)
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == "ExecutePlatformWithRetryAsync" && candidate.GetParameters().Length == 13);
        var payload = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["resolvedAccountName"] = model.Account.Username,
            ["applicationCode"] = "APP-LIVE-SQL",
            ["operation"] = operation,
            ["expectedPermissionState"] = expectedPermissionState,
            ["correlationId"] = Guid.NewGuid().ToString()
        };
        if (odbcDestination is not null) payload["odbcResolvedDestination"] = odbcDestination;
        if (odbcAuthorizedDestination is not null) payload[OdbcOperationDestination.PayloadKey] = odbcAuthorizedDestination;
        var invocation = (Task)method.Invoke(
            service,
            [model.Connector, model.Role, null, model.Account, effectiveCommand, operation, payload, string.Empty, true, false,
                CancellationToken.None, onExternalMutation, null])!;
        await invocation;
        return method.ReturnType.GetProperty("Result")!.GetValue(invocation)!;
    }

    private static void AssertSuccessful(object result)
    {
        Assert.True(ReadBoolean(result, "Executed"));
        Assert.True(ReadBoolean(result, "Verified"), ReadString(result, "Error"));
        Assert.Equal("Executed", ReadString(result, "Status"));
    }

    private static void AssertEvidence(
        object result,
        bool permissionPresent,
        bool transactionRolledBack
    )
    {
        using var document = JsonDocument.Parse(ReadString(result, "StructuredOutputJson"));
        Assert.Equal(permissionPresent, document.RootElement.GetProperty("permissionPresent").GetBoolean());
        Assert.Equal(transactionRolledBack, document.RootElement.GetProperty("transactionRolledBack").GetBoolean());
        Assert.Equal("SATX_TEST_ROLE", document.RootElement.GetProperty("resourceExternalReference").GetString());
        Assert.Equal("SATX_TEST_USER", document.RootElement.GetProperty("accountName").GetString());
    }

    private static bool ReadBoolean(
        object result,
        string propertyName
    )
    {
        return (bool)result.GetType().GetProperty(propertyName)!.GetValue(result)!;
    }

    private static string ReadString(
        object result,
        string propertyName
    )
    {
        return (string)result.GetType().GetProperty(propertyName)!.GetValue(result)!;
    }

    private static async Task CreateTestDatabaseAsync(
        string masterConnectionString,
        string databaseName
    )
    {
        EnsureSafeDatabaseName(databaseName);
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {QuoteIdentifier(databaseName)}";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CreateRoleTableAsync(
        string server,
        string databaseName
    )
    {
        await using var connection = new SqlConnection(BuildDatabaseConnectionString(server, databaseName));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE dbo.ApplicationUserRoles
            (
                UserName nvarchar(256) NOT NULL,
                ApplicationCode nvarchar(128) NOT NULL,
                RoleCode nvarchar(512) NOT NULL,
                Status nvarchar(32) NOT NULL,
                UpdatedAt datetime2 NULL,
                UpdatedBy nvarchar(128) NULL,
                CONSTRAINT PK_ApplicationUserRoles PRIMARY KEY (UserName, ApplicationCode, RoleCode)
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CreateAccessAssignmentTableAsync(
        string server,
        string databaseName
    )
    {
        await using var connection = new SqlConnection(BuildDatabaseConnectionString(server, databaseName));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE dbo.ApplicationUserRoles
            (
                UserName nvarchar(256) NOT NULL,
                ApplicationCode nvarchar(128) NOT NULL,
                RoleCode nvarchar(512) NOT NULL,
                Status nvarchar(32) NOT NULL
            );

            INSERT dbo.ApplicationUserRoles(UserName, ApplicationCode, RoleCode, Status)
            VALUES (N'SATX_TEST_USER', N'APP-LIVE-SQL', N'G2', N'Active');
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountRowsAsync(
        string server,
        string databaseName
    )
    {
        return await ExecuteScalarAsync(server, databaseName, "SELECT COUNT(*) FROM dbo.ApplicationUserRoles");
    }

    private static async Task<int> CountActiveRowsAsync(
        string server,
        string databaseName
    )
    {
        return await ExecuteScalarAsync(server, databaseName, "SELECT COUNT(*) FROM dbo.ApplicationUserRoles WHERE Status=N'Active'");
    }

    private static async Task<int> ExecuteScalarAsync(
        string server,
        string databaseName,
        string sql
    )
    {
        await using var connection = new SqlConnection(BuildDatabaseConnectionString(server, databaseName));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task ExecuteNonQueryAsync(
        string server,
        string databaseName,
        string sql
    )
    {
        await using var connection = new SqlConnection(BuildDatabaseConnectionString(server, databaseName));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropTestDatabaseAsync(
        string masterConnectionString,
        string databaseName
    )
    {
        EnsureSafeDatabaseName(databaseName);
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID(N'{databaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE {QuoteIdentifier(databaseName)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE {QuoteIdentifier(databaseName)};
            END
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static string BuildDatabaseConnectionString(
        string server,
        string databaseName
    )
    {
        return new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            TrustServerCertificate = true,
            ConnectTimeout = 10
        }.ConnectionString;
    }

    private static string QuoteIdentifier(string value)
    {
        return "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    private static void EnsureSafeDatabaseName(string databaseName)
    {
        if (!Regex.IsMatch(databaseName, "^SATAxisConnectorTest_[0-9a-f]{32}$", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("El nombre de la base temporal no cumple el patrón seguro esperado.");
    }

    private sealed record LiveSqlRoleModel(
        TechnicalConnection TechnicalConnection,
        Connector Connector,
        Account Account,
        TechnicalRole Role
    );
    private sealed record LiveSqlHierarchyModel(
        Connector Connector,
        Account Account,
        IReadOnlyDictionary<string, TechnicalRole> Roles,
        IReadOnlyDictionary<string, TechnicalPermission> Permissions
    );

    private sealed class ObservationSqlRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class PassThroughSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value)
        {
            return false;
        }
        public string Protect(string? plainText)
        {
            return plainText ?? string.Empty;
        }
        public string Unprotect(string? protectedText)
        {
            return protectedText ?? string.Empty;
        }
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }
}

public sealed class LiveSqlServerFactAttribute : FactAttribute
{
    public LiveSqlServerFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS"), "1", StringComparison.Ordinal))
            Skip = "Requiere SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS=1 y un SQL Server de laboratorio autorizado.";
    }
}
