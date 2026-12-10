using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [Fact]
    public async Task SqlExecutionErrorsDescribeTheCauseWithoutExposingExternalDetails()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE dbo.DetalleSecreto (Id int NOT NULL PRIMARY KEY); INSERT INTO dbo.DetalleSecreto VALUES (1);";
        await command.ExecuteNonQueryAsync();
        var cases = new[]
        {
            ("INSERT INTO dbo.DetalleSecreto DEFAULT VALUES;", 515, "columna obligatoria"),
            ("INSERT INTO dbo.DetalleSecreto VALUES (1);", 2627, "clave duplicada"),
            ("SELECT ColumnaSecreta FROM dbo.DetalleSecreto;", 207, "columna o tabla inexistente"),
            ("SELECT * FROM dbo.TablaSecretaInexistente;", 208, "columna o tabla inexistente")
        };
        foreach (var (sql, code, text) in cases)
        {
            command.CommandText = sql;
            var failure = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(code, failure.Number);
            var message = AccessImpactService.BuildSafePlatformExecutionFailureMessage("SQL_PRUEBA", failure);
            Assert.Contains(text, message);
            Assert.Contains($"código {code}", message);
            Assert.DoesNotContain("Secreto", message);
            Assert.DoesNotContain("credenciales", message);
        }
    }

    [Theory]
    [InlineData("query-present", "TechnicalError", 0, "resolve", false)]
    [InlineData("query-absent", "Verified", 2, "resolve", false)]
    [InlineData("fail", "NotFound", 0, "resolve", false)]
    [InlineData("query-present", "Verified", 0, "fail", false)]
    [InlineData("query-present", "Verified", 0, "resolve-not-found", false)]
    [InlineData("query-present", "TechnicalError", 0, "resolve", true)]
    public async Task ExplicitModelSynchronizationReadsFreshIdentityOnceAndObservesBeforeContinuing(
        string queryMode, string initialIdentityState, int expectedGrants, string identityMode, bool retireFirst)
    {
        var invocationLog = Path.Combine(Path.GetTempPath(), "SATAxisRecovery_" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            var executable = ResolveExternalProcessAdapterPath();
            string Command(string mode) => JsonSerializer.Serialize(new
            {
                executable, arguments = new[] { mode, "--invocation-log", invocationLog },
                workingDirectory = Path.GetDirectoryName(executable), successExitCodes = new[] { 0 }
            });
            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            await using var fixtureContext = fixture.CreateContext();
            var (db, firstDefinition) = await CreateExternalResolutionTestContextAsync(
                TechnicalConnectionTypes.CommandLine, "CommandLine", Command(identityMode),
                fixtureContext.Database.GetConnectionString());
            await using (db)
            {
                db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
                db.SystemParameters.Add(new SystemParameter { Key = WorkerDispatchParameterKeys.TechnicalAccessChange,
                    Value = WorkerDispatchModes.AutomaticAfterApproval });
                var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
                connector.ReadOnlyMode = false;
                connector.SupportsRemediation = true;
                var person = new Person { EmployeeNumber = "RECOVERY", FirstName = "Persona", LastName = "Recuperación" };
                var application = new BusinessApplication { Code = "APP-SECOND", Name = "Segunda Aplicación" };
                var labor = new LaborRole { Code = "RECOVERY", Name = "Rol vigente" };
                db.AddRange(person, application, labor);
                await db.SaveChangesAsync();
                var account = new Account { PersonId = person.Id, TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId,
                    Username = "cuenta-recuperacion", Status = "Active" };
                var secondDefinition = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
                db.AddRange(account, secondDefinition);
                await db.SaveChangesAsync();
                var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                    TechnicalConnectionId = connector.TechnicalConnectionId, ResolutionStatus = initialIdentityState,
                    LastOperationStatus = "IdentityResolutionBlocked" };
                if (identityMode != "resolve")
                {
                    identity.ExternalAccountId = "EXT-cuenta-recuperacion";
                    identity.ExternalAccountIdType = "TestId";
                    identity.ExternalScope = ConnectorAccountIdentification.From(connector, firstDefinition.BusinessApplicationId).ExternalAccountScope;
                }
                db.Add(identity);
                await db.SaveChangesAsync();
                foreach (var definition in new[] { firstDefinition, secondDefinition })
                {
                    db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                        AccountTechnicalConnectionId = identity.Id, BusinessApplicationConnectorId = definition.Id });
                    var resource = new TechnicalAccessResource { Code = "RECOVERY-" + definition.Id,
                        TechnicalConnectionId = connector.TechnicalConnectionId, BusinessApplicationId = definition.BusinessApplicationId };
                    db.Add(resource);
                    await db.SaveChangesAsync();
                    var permission = new TechnicalPermission { Code = "RECOVERY-" + definition.Id, Name = "Acceso " + definition.Id,
                        BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = connector.Id,
                        TechnicalAccessResourceId = resource.Id };
                    db.Add(permission);
                    await db.SaveChangesAsync();
                    db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id });
                    foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                        db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id,
                            OperationType = operation, ExecutionMode = "InheritConnector" });
                }
                db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
                foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                    db.Add(new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = operation,
                        ExecutionMode = "Automatic", CommandTemplate = Command(operation == "Query" ? queryMode
                            : operation == "Verify" ? "verify-true" : "success"), MaxRetries = 1,
                        IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor });
                var historical = new AccessRemediationTask { TaskNumber = "RECOVERY-HISTORY", PersonId = person.Id,
                    AccountId = account.Id, AccountTechnicalConnectionId = identity.Id,
                    RemediationType = "GovernedAccountResolveOrLink", Status = AccessRemediationStatuses.Failed,
                    ResultSummary = "{\"failureCode\":\"EXTERNAL_IDENTITY_QUERY_FAILED\",\"externalMutationStarted\":false}" };
                db.Add(historical);
                await db.SaveChangesAsync();
                var audit = new IdentityTestAuditWriter();
                var queue = new ExecutionQueueService(db);
                var firstPermission = await db.TechnicalPermissions.OrderBy(x => x.Id).FirstAsync();
                if (retireFirst)
                {
                    firstPermission.Status = "Inactive";
                    db.Add(new AccountTechnicalPermissionAssignment { AccountId = account.Id,
                        TechnicalPermissionId = firstPermission.Id, ObservedState = TechnicalAccessAssignmentStates.Present,
                        LastObservedAt = DateTimeOffset.UtcNow.AddHours(-1) });
                    await db.SaveChangesAsync();
                }
                var historicalGrant = new AccessRemediationTask { TaskNumber = "RECOVERY-EFECTO-POSIBLE",
                    PersonId = person.Id, AccountId = account.Id, ConnectorId = connector.Id,
                    BusinessApplicationId = firstPermission.BusinessApplicationId, AccountTechnicalConnectionId = identity.Id,
                    TechnicalPermissionId = firstPermission.Id, RemediationType = "GovernedPermissionGrant",
                    Status = AccessRemediationStatuses.Failed, IsAutomatic = true,
                    ResultSummary = "{\"externalMutationStarted\":true,\"phase\":\"DespuesDeIniciarPlataforma\"}" };
                db.Add(historicalGrant);
                await db.SaveChangesAsync();
                var historicalJob = await queue.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.AccessRemediationExecution,
                    QueueName: ExecutionQueueNames.IamAccess, EntityType: nameof(AccessRemediationTask),
                    InternalEntityId: historicalGrant.Id, PayloadJson: JsonSerializer.Serialize(new { accessRemediationTaskId = historicalGrant.Id })));
                var storedHistoricalJob = await db.ExecutionQueueItems.SingleAsync(x => x.Id == historicalJob.Id);
                storedHistoricalJob.Status = ExecutionQueueStatuses.Failed;
                storedHistoricalJob.Attempts = 1;
                storedHistoricalJob.FinishedAt = DateTimeOffset.UtcNow;
                storedHistoricalJob.ResultJson = historicalGrant.ResultSummary;
                await db.SaveChangesAsync();
                var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
                    new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit, queue);
                var impact = new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db),
                    null!, recipients);
                var planned = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new AccessImpactRequest(Reason: "Sincronización explícita de recuperación", SynchronizePhysicalState: true));
                Assert.NotNull(planned);
                Assert.Equal(2, planned!.Reconciliation!.GeneratedTasks);
                Assert.Equal(2, planned.Reconciliation.EvaluatedRecipients);
                Assert.Equal(1, planned.Reconciliation.GeneratedIdentityTasks);
                var synchronizationOrigin = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "SATAxis.SincronizacionExplicita"
                    && x.EntityType == nameof(Person) && x.EntityId == person.Id);
                var synchronizationTasks = await db.AccessRemediationTasks.Where(x => x.Id != historical.Id
                    && (x.RemediationType == "GovernedAccountResolveOrLink"
                        || x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization")).ToArrayAsync();
                Assert.Equal(3, synchronizationTasks.Length);
                Assert.All(synchronizationTasks, task =>
                {
                    Assert.Equal("Sincronización explícita de recuperación", task.Justification);
                    var context = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
                    Assert.NotNull(context);
                    Assert.Equal(synchronizationOrigin.PublicId, context!.OriginTaskId);
                    Assert.Equal("Unknown", context.AuthorKind);
                });
                var synchronizationTaskIds = synchronizationTasks.Select(x => x.Id).ToArray();
                var synchronizationOrigins = await db.AccessRemediationTaskOrigins
                    .Where(x => !x.IsDeleted && synchronizationTaskIds.Contains(x.AccessRemediationTaskId)).ToArrayAsync();
                Assert.Equal(synchronizationTasks.Length, synchronizationOrigins.Length);
                Assert.All(synchronizationOrigins, link => Assert.Equal(synchronizationOrigin.Id, link.ExecutionQueueItemId));
                Assert.DoesNotContain(await db.AccessRemediationTasks.ToListAsync(), x => x.Id != historicalGrant.Id
                    && x.RemediationType == "GovernedPermissionGrant");
                var duplicate = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new AccessImpactRequest(Reason: "Segundo clic", SynchronizePhysicalState: true));
                Assert.Equal("NeedsAttention", duplicate!.Reconciliation!.Outcome);
                Assert.Equal(1, await db.AccessRemediationTasks.CountAsync(x => !x.IsDeleted && x.RemediationType == "GovernedAccountResolveOrLink"
                    && x.Id != historical.Id));
                var dispatcher = new ExecutionQueueJobDispatcher(
                    [new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!)],
                    new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
                for (var index = 0; index < 3; index++)
                {
                    var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("recuperacion", TimeSpan.FromMinutes(10)));
                    var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == claimed.EntityId);
                    Assert.DoesNotContain("PermissionGrant", task.RemediationType);
                    var completion = await dispatcher.ProcessAsync(claimed, new IdentityTestRuntime(), CancellationToken.None);
                    Assert.True((identityMode == "resolve" && (index == 0 || queryMode != "fail")) == completion.Success,
                        $"Consulta {index}: {completion.ErrorCode}; {completion.ErrorMessage}; {completion.ResultJson}");
                    await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "recuperacion", completion);
                }
                var calls = File.ReadAllLines(invocationLog);
                Assert.Equal(identityMode == "resolve-not-found" ? 2 : 1, calls.Count(x => x == identityMode));
                Assert.Equal(identityMode == "resolve" ? 2 : 0, calls.Count(x => x == queryMode));
                if (identityMode != "resolve") Assert.Equal("EXT-cuenta-recuperacion", identity.ExternalAccountId);
                Assert.Equal(AccessRemediationStatuses.Failed, historical.Status);
                Assert.Contains("EXTERNAL_IDENTITY_QUERY_FAILED", historical.ResultSummary);
                Assert.Equal(AccessRemediationStatuses.Failed, historicalGrant.Status);
                Assert.Equal(ExecutionQueueStatuses.Failed, storedHistoricalJob.Status);
                Assert.Equal(1, storedHistoricalJob.Attempts);
                Assert.Equal(storedHistoricalJob.ResultJson, historicalGrant.ResultSummary);
                Assert.NotNull((await queue.GetByInternalIdAsync(historicalJob.Id))!.RetryBlockReason);
                Assert.Equal(expectedGrants, await db.AccessRemediationTasks.CountAsync(x => x.Id != historicalGrant.Id
                    && x.RemediationType == "GovernedPermissionGrant"));
                Assert.Equal(retireFirst ? 1 : 0, await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == "GovernedPermissionRevoke"));
                if (identityMode == "resolve" && queryMode == "query-present")
                    Assert.Equal(2, await db.AccountTechnicalPermissionAssignments.CountAsync(x => x.ObservedState == "Present"));
                if (expectedGrants == 0 && !retireFirst) Assert.Null(await queue.ClaimNextAsync("recuperacion", TimeSpan.FromMinutes(10)));
                else Assert.NotNull(await queue.ClaimNextAsync("recuperacion", TimeSpan.FromMinutes(10)));
            }
        }
        finally { if (File.Exists(invocationLog)) File.Delete(invocationLog); }
    }
}
