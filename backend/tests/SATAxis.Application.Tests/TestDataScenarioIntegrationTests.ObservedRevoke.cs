using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ObservedExcessWithoutRecipientRevokesOnlyItsSqlPermission()
        => ExecuteObservedRevokeAsync(authorizedException: false);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task NewAuthorizedExceptionCancelsObservedRevokeBeforeAnySqlMutation()
        => ExecuteObservedRevokeAsync(authorizedException: true);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task SharedPhysicalTargetBlocksObservedRevokeBeforeAnySqlMutation()
        => ExecuteObservedRevokeAsync(authorizedException: false, sharedTarget: true);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task UncertainObservedRevokeQueriesSqlWithoutRepeatingExternalEffect()
        => ExecuteObservedRevokeAsync(authorizedException: false, uncertainEffect: true);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ConcurrentSqlCaptureVerificationConvergesOnOneExternalIdentity()
        => ExecuteObservedRevokeAsync(authorizedException: false, concurrentCapture: true);

    private static Task ExecuteObservedRevokeAsync(bool authorizedException, bool sharedTarget = false,
        bool uncertainEffect = false, bool concurrentCapture = false)
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var sql = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            Assert.StartsWith("SATAxisDemoOriginTest_", sql.InitialCatalog);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE dbo.ObservedRevokeAccess (
                    UserName nvarchar(128) NOT NULL, ApplicationCode nvarchar(128) NOT NULL,
                    RoleCode nvarchar(128) NOT NULL, Status nvarchar(32) NOT NULL,
                    CONSTRAINT PK_ObservedRevokeAccess PRIMARY KEY (UserName, ApplicationCode, RoleCode));
                INSERT dbo.ObservedRevokeAccess VALUES
                    (N'OBSERVED_USER', N'APP-OBSERVED', N'EXCESS', N'Active'),
                    (N'OBSERVED_USER', N'APP-OBSERVED', N'OTHER', N'Active');
                """);
            var platform = new TechnicalPlatform { Code = "PLATFORM-OBSERVED", Name = "Plataforma SQL aislada",
                Type = TechnicalConnectionTypes.SqlServer, Status = "Active" };
            var application = new BusinessApplication { Code = "APP-OBSERVED", Name = "Aplicación aislada", Status = "Active" };
            var person = new Person { EmployeeNumber = "OBSERVED-USER", FirstName = "Persona", LastName = "Observada",
                EmploymentStatus = "Active" };
            var campaign = new CertificationCampaign { Code = "OBSERVED-REVOKE", Name = "Revocación observada" };
            db.AddRange(platform, application, person, campaign);
            await db.SaveChangesAsync();

            // El contrato de Query/Verify exige ausencia explícita; cero filas significa desconocido.
            const string query = "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.ObservedRevokeAccess WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode AND Status=N'Active') THEN 1 ELSE 0 END";
            var configuration = new Dictionary<string, object?>
            {
                ["accountSource"] = "Custom",
                ["externalAccountIdType"] = "Login",
                ["lookupByExternalIdCommandTemplate"] = "SELECT TOP (2) UserName AS ExternalAccountId, N'Login' AS ExternalAccountIdType, UserName AS ResolvedAccountName FROM dbo.ObservedRevokeAccess WHERE UserName=@ExternalAccountId GROUP BY UserName",
                ["lookupByNameCommandTemplate"] = "SELECT TOP (2) UserName AS ExternalAccountId, N'Login' AS ExternalAccountIdType, UserName AS ResolvedAccountName FROM dbo.ObservedRevokeAccess WHERE UserName=@UserName GROUP BY UserName",
                ["sqlServer"] = sql.DataSource, ["sqlDatabase"] = sql.InitialCatalog,
                ["sqlIntegratedSecurity"] = true, ["sqlEncrypt"] = false, ["sqlTrustServerCertificate"] = true,
                ["applicationCode"] = application.Code, ["sqlRoleTable"] = "ObservedRevokeAccess",
                ["queryCommandTemplate"] = query, ["verificationCommandTemplate"] = query,
                ["revokeCommandTemplate"] = "UPDATE dbo.ObservedRevokeAccess SET Status=N'Revoked' WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode",
                ["sqlCapturePreviousState"] = false
            };
            var connection = new TechnicalConnection { Code = "CONNECTION-OBSERVED", Name = "Conexión SQL aislada",
                Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id, Status = "Active",
                ConfigurationJson = JsonSerializer.Serialize(configuration) };
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id,
                Username = "OBSERVED_USER", AccountType = "Named", Status = "Active" };
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "OBSERVED-REVOKE-1" };
            db.AddRange(connection, account, run);
            await db.SaveChangesAsync();

            var connector = new Connector { Code = "CONNECTOR-OBSERVED", Name = "Conector SQL aislado",
                TechnicalConnectionId = connection.Id, Status = "Active", SupportsRemediation = true,
                ReadOnlyMode = false, OperationalConfigurationJson = JsonSerializer.Serialize(configuration) };
            db.Add(connector);
            await db.SaveChangesAsync();
            var relation = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id,
                ExternalAccountId = account.Username, ExternalAccountIdType = "Login",
                ExternalScope = ConnectorAccountIdentification.From(connector, application.Id).ExternalAccountScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            var resource = new TechnicalAccessResource { Code = "RESOURCE-EXCESS",
                TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id,
                ResourceType = TechnicalAccessResourceTypes.PlatformRole, ExternalReference = "EXCESS",
                ExternalReferenceType = "SqlRoleCode", ExternalScope = string.Empty };
            db.AddRange(relation, resource);
            await db.SaveChangesAsync();

            var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = application.Id,
                ConnectorId = connector.Id };
            var permission = new TechnicalPermission { Code = "EXCESS", Name = "Permiso excesivo",
                BusinessApplicationId = application.Id, ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id, Action = "SqlCustomCommand", Status = "Active" };
            db.AddRange(applicationConnector, permission);
            await db.SaveChangesAsync();
            if (concurrentCapture)
            {
                relation.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
                relation.ExternalAccountId = null;
                await db.SaveChangesAsync();
                var barrier = new ConcurrentVerificationSaveBarrier();
                var options = new DbContextOptionsBuilder<SataxisDbContext>()
                    .UseSqlServer(sql.ConnectionString, serverOptions => serverOptions
                        .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                    .AddInterceptors(barrier).Options;
                await using var first = new SataxisDbContext(options);
                await using var second = new SataxisDbContext(options);
                async Task<bool> VerifyAsync(SataxisDbContext context)
                {
                    var observedAccount = await context.Accounts.SingleAsync(x => x.Id == account.Id);
                    var observedConnector = await context.Connectors.Include(x => x.TechnicalConnection)
                        .SingleAsync(x => x.Id == connector.Id);
                    var impact = new AccessImpactService(context, new NullAuditWriter(),
                        new EffectiveAccessCalculationService(context), new PassThroughSecretProtector());
                    return await impact.VerifyCapturedSqlAccountAsync(observedAccount, observedConnector,
                        application.Id, 1, account.Username, default);
                }
                var results = await Task.WhenAll(VerifyAsync(first), VerifyAsync(second));
                Assert.All(results, Assert.True);
                await using var verification = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                    .UseSqlServer(sql.ConnectionString, serverOptions => serverOptions
                        .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
                var stored = await verification.AccountTechnicalConnections.AsNoTracking()
                    .Where(x => x.AccountId == account.Id && x.TechnicalConnectionId == connection.Id)
                    .ToArrayAsync();
                Assert.Single(stored);
                Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, stored[0].ResolutionStatus);
                Assert.Equal(account.Username, stored[0].ExternalAccountId);
                Assert.Empty(await verification.AccessRemediationTasks.ToListAsync());
                return;
            }
            foreach (var operation in new[] { "Query", "Verify", "Revoke" })
            {
                db.ConnectorOperationConfigurations.Add(new ConnectorOperationConfiguration
                {
                    ConnectorId = connector.Id,
                    OperationType = operation, ExecutionMode = TechnicalPermissionExecutionModes.Automatic,
                    CommandTemplate = operation == "Revoke" ? (string)configuration["revokeCommandTemplate"]! : query
                });
                db.TechnicalPermissionOperations.Add(new TechnicalPermissionOperation
                {
                    TechnicalPermissionId = permission.Id, OperationType = operation,
                    ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector
                });
            }
            await db.SaveChangesAsync();

            var connectorRun = new ConnectorRun { ConnectorId = connector.Id,
                TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id,
                TechnicalConnectionType = connection.Type, Status = ConnectorRunStatuses.Completed };
            db.Add(connectorRun);
            await db.SaveChangesAsync();
            var detectedAccount = new DetectedAccount { ConnectorRunId = connectorRun.Id, AccountId = account.Id,
                PersonId = person.Id, ExternalId = account.Username,
                Username = account.Username, RawJson = "{}" };
            var detectedAccess = new DetectedTechnicalAccess { ConnectorRunId = connectorRun.Id,
                AccountId = account.Id, PersonId = person.Id, TechnicalPlatformId = platform.Id,
                BusinessApplicationId = application.Id, TechnicalPermissionId = permission.Id,
                ExternalTechnicalAccessId = "EXCESS", TechnicalAccessCode = permission.Code };
            db.AddRange(detectedAccount, detectedAccess);
            await db.SaveChangesAsync();

            var item = new CertificationItem { CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = run.Id, SequenceNumber = 1, PersonId = person.Id,
                AccountId = account.Id, BusinessApplicationId = application.Id, TechnicalPlatformId = platform.Id,
                TechnicalPermissionId = permission.Id, IsObservedAccess = true,
                AccessComparisonResult = CertificationAccessComparisonResults.Excess,
                ObservedAccessSourcesJson = JsonSerializer.Serialize(new[] {
                    new CertificationObservedSource("PlatformConnector", connector.Id, connectorRun.Id,
                        "EXCESS", connector.Code, DateTimeOffset.UtcNow, "normalized-access:" + detectedAccess.Id) }) };
            db.Add(item);
            await db.SaveChangesAsync();
            var deviation = new AccessDeviation { CertificationCampaignId = campaign.Id,
                CertificationItemId = item.Id, PersonId = person.Id, AccountId = account.Id,
                BusinessApplicationId = application.Id, TechnicalPlatformId = platform.Id,
                TechnicalPermissionId = permission.Id, DeviationType = AccessDeviationTypes.UnauthorizedAccess,
                Status = AccessDeviationStatuses.Open };
            db.Add(deviation);
            await db.SaveChangesAsync();

            var taskService = new AccessRemediationTaskService(db, new NullAuditWriter(), null!, null!);
            var request = new CreateAccessRemediationRequest(deviation.PublicId, null, null,
                "GovernedPermissionRevoke", "Revoke", IsAutomatic: true);
            if (sharedTarget)
            {
                db.Add(new TechnicalPermission { Code = "SHARED-ALIAS", Name = "Otro uso del mismo destino",
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id,
                    TechnicalAccessResourceId = resource.Id, Action = "SqlCustomCommand", Status = "Active" });
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => taskService.CreateAsync(request));
                Assert.Empty(await db.AccessRemediationTasks.ToListAsync());
                await using var unchanged = new SqlConnection(sql.ConnectionString);
                await unchanged.OpenAsync();
                await using var command = unchanged.CreateCommand();
                command.CommandText = "SELECT Status FROM dbo.ObservedRevokeAccess WHERE UserName=N'OBSERVED_USER' AND RoleCode=N'EXCESS'";
                Assert.Equal("Active", (string?)await command.ExecuteScalarAsync());
                return;
            }
            var task = await taskService.CreateAsync(request);
            Assert.Null(task.ApplicationConnectorAccountRecipientId);
            Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync());

            if (uncertainEffect)
            {
                task.Status = AccessRemediationStatuses.Failed;
                task.ResultSummary = "{\"externalMutationStarted\":true}";
                task.ErrorMessage = "Resultado externo incierto de prueba";
                var original = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                    QueueName = ExecutionQueueNames.IamAccess, EntityType = nameof(AccessRemediationTask),
                    EntityId = task.Id, Status = ExecutionQueueStatuses.Failed, Attempts = 1,
                    ResultJson = task.ResultSummary, ErrorMessage = task.ErrorMessage,
                    CorrelationId = Guid.NewGuid().ToString("N") };
                db.Add(original);
                await db.SaveChangesAsync();
                await db.Database.ExecuteSqlRawAsync("UPDATE dbo.ObservedRevokeAccess SET Status=N'Revoked' WHERE UserName=N'OBSERVED_USER' AND RoleCode=N'EXCESS'");
                var queue = new ExecutionQueueService(db);
                // El snapshot admite repetición idempotente; este recorrido elige sólo observar.
                var beforeObservation = (await queue.GetByInternalIdAsync(original.Id))!;
                Assert.Equal(ExecutionQueueStatuses.Failed, beforeObservation.Status);
                Assert.Equal(1, beforeObservation.Attempts);
                var observation = new AccessRemediationObservationService(db, queue, new NullAuditWriter());
                var queued = (await observation.QueueForExecutionAsync(original.PublicId, "Consulta segura de prueba"))!;
                var observationItem = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
                observationItem.Status = ExecutionQueueStatuses.Running;
                observationItem.LockedByWorkerName = "worker-observed-test";
                observationItem.Attempts = 1;
                await db.SaveChangesAsync();
                var observer = new AccessImpactService(db, new NullAuditWriter(),
                    new EffectiveAccessCalculationService(db), new PassThroughSecretProtector());
                var observationResult = await observer.ObserveAsync(observationItem.Id, "worker-observed-test");
                Assert.Equal("Verified", observationResult.Status);
                Assert.Contains("ausente", observationResult.Message, StringComparison.OrdinalIgnoreCase);
                db.ChangeTracker.Clear();
                Assert.Equal(AccessRemediationStatuses.Failed,
                    await db.AccessRemediationTasks.Where(x => x.Id == task.Id).Select(x => x.Status).SingleAsync());
                Assert.Equal("{\"externalMutationStarted\":true}",
                    await db.AccessRemediationTasks.Where(x => x.Id == task.Id).Select(x => x.ResultSummary).SingleAsync());
                var originalAfterObservation = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == original.Id);
                Assert.Equal(ExecutionQueueStatuses.Failed, originalAfterObservation.Status);
                Assert.Equal(1, originalAfterObservation.Attempts);
                Assert.Equal("{\"externalMutationStarted\":true}", originalAfterObservation.ResultJson);
                Assert.Empty(await db.AutomatedRemediationRuns.ToListAsync());
                await using var observedExternal = new SqlConnection(sql.ConnectionString);
                await observedExternal.OpenAsync();
                await using var observedCheck = observedExternal.CreateCommand();
                observedCheck.CommandText = "SELECT RoleCode, Status FROM dbo.ObservedRevokeAccess WHERE UserName=N'OBSERVED_USER' ORDER BY RoleCode";
                await using var observedReader = await observedCheck.ExecuteReaderAsync();
                var observedStates = new Dictionary<string, string>();
                while (await observedReader.ReadAsync()) observedStates.Add(observedReader.GetString(0), observedReader.GetString(1));
                Assert.Equal("Revoked", observedStates["EXCESS"]);
                Assert.Equal("Active", observedStates["OTHER"]);
                return;
            }

            if (authorizedException)
            {
                var approver = new SysUser { Username = "observed-approver", DisplayName = "Aprobador de prueba" };
                db.Add(approver);
                await db.SaveChangesAsync();
                db.Add(new AccessPolicyException { CertificationCampaignId = campaign.Id,
                    CertificationItemId = item.Id, AccessDeviationId = deviation.Id,
                    ApprovedBySysUserId = approver.Id, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                    Justification = "Acceso temporal autorizado después de la certificación" });
                await db.SaveChangesAsync();
            }

            var executor = new AccessImpactService(db, new NullAuditWriter(),
                new EffectiveAccessCalculationService(db), new PassThroughSecretProtector());
            var result = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                new AutomatedRemediationRequest(IsDryRun: false, ConnectorId: connector.PublicId, Operation: "Revoke"));
            Assert.NotNull(result);
            Assert.True(result.Status == (authorizedException ? AccessRemediationStatuses.Cancelled
                : AccessRemediationStatuses.Verified), JsonSerializer.Serialize(result));
            await using var external = new SqlConnection(sql.ConnectionString);
            await external.OpenAsync();
            await using var check = external.CreateCommand();
            check.CommandText = "SELECT RoleCode, Status FROM dbo.ObservedRevokeAccess WHERE UserName=N'OBSERVED_USER' ORDER BY RoleCode";
            await using var reader = await check.ExecuteReaderAsync();
            var states = new Dictionary<string, string>();
            while (await reader.ReadAsync()) states.Add(reader.GetString(0), reader.GetString(1));
            Assert.Equal(authorizedException ? "Active" : "Revoked", states["EXCESS"]);
            Assert.Equal("Active", states["OTHER"]);
            db.ChangeTracker.Clear();
            Assert.Equal(authorizedException ? AccessRemediationStatuses.Cancelled : AccessRemediationStatuses.Verified,
                await db.AccessRemediationTasks.AsNoTracking().Where(x => x.Id == task.Id).Select(x => x.Status).SingleAsync());
        });

    private sealed class ConcurrentVerificationSaveBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrivals) == 2) _bothArrived.TrySetResult();
            await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return result;
        }
    }
}
