using System.Text.Json;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [Theory]
    [InlineData("LinkedApplications", "query-present", false)]
    [InlineData("ConnectorApplications", "query-present", false)]
    [InlineData("ConnectorApplications", "query-absent", false)]
    [InlineData("ConnectorApplications", "fail", false)]
    [InlineData("ConnectorApplications", "query-present", true)]
    [InlineData("ConnectorApplications", "query-present", false, true)]
    [InlineData("ConnectorApplications", "query-present", false, false, true)]
    [InlineData("ConnectorApplications", "query-absent", false, false, false, true)]
    [InlineData("ConnectorApplications", "query-present", false, false, false, false, true)]
    [InlineData("LinkedApplications", "query-present", false, false, false, false, false, true)]
    [InlineData("LinkedApplications", "query-absent", false, false, false, false, false, true)]
    [InlineData("ConnectorApplications", "query-present", false, false, false, false, false, true)]
    [InlineData("ConnectorApplications", "query-absent", false, false, false, false, false, true)]
    [InlineData("ConnectorApplications", "query-present", false, false, false, false, false, false, true)]
    public async Task SelectedSynchronizationUsesExactAccountConnectorsWithoutCertificationSql(
        string applicationScope, string queryMode, bool sharedResource, bool newExpectedAccess = false,
        bool roleTarget = false, bool capturedObservation = false, bool concurrentRequests = false,
        bool directAuthorization = false, bool expectedWithoutRecipient = false)
    {
        var log = Path.Combine(Path.GetTempPath(), "SATAxisSelectedSync_" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            var executable = ResolveExternalProcessAdapterPath();
            string Command(string mode) => JsonSerializer.Serialize(new {
                executable, arguments = new[] { mode, "--invocation-log", log },
                workingDirectory = Path.GetDirectoryName(executable), successExitCodes = new[] { 0 }
            });
            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            await using var fixtureContext = fixture.CreateContext();
            var (db, linkedDefinition) = await CreateExternalResolutionTestContextAsync(
                TechnicalConnectionTypes.CommandLine, "CommandLine", Command("resolve"),
                fixtureContext.Database.GetConnectionString());
            await using (db)
            {
                db.SystemParameters.AddRange(
                    new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" },
                    new SystemParameter { Key = WorkerDispatchParameterKeys.TechnicalAccessChange,
                        Value = WorkerDispatchModes.AutomaticAfterApproval });
                if (expectedWithoutRecipient)
                    db.SystemParameters.AddRange(
                        new SystemParameter { Key = "LogicalAccountResolution.ExistingAccountLinkMode", Value = "Automatic" },
                        new SystemParameter { Key = "LogicalAccountResolution.UnattendedAction", Value = "AttemptAutomatic" });
                var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
                connector.ReadOnlyMode = false;
                connector.SupportsRemediation = true;
                var person = new Person { EmployeeNumber = "SCOPE", FirstName = "Persona", LastName = "Alcance" };
                var application = new BusinessApplication { Code = "SIN-VINCULO", Name = "Aplicación sin vínculo" };
                var labor = new LaborRole { Code = "SCOPE", Name = "Acceso esperado" };
                var otherConnector = new Connector { Code = "FUERA", Name = "Conector ajeno",
                    TechnicalConnectionId = connector.TechnicalConnectionId };
                db.AddRange(person, application, labor, otherConnector);
                await db.SaveChangesAsync();
                var account = new Account { PersonId = person.Id, Username = "cuenta-elegida",
                    TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
                var otherAccount = new Account { PersonId = person.Id, Username = "cuenta-no-elegida",
                    TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
                var unlinkedDefinition = new BusinessApplicationConnector {
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id };
                db.AddRange(account, otherAccount, unlinkedDefinition);
                await db.SaveChangesAsync();
                db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id,
                    ConnectorId = otherConnector.Id });
                var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                    TechnicalConnectionId = connector.TechnicalConnectionId, ResolutionStatus = "NotFound" };
                db.AddRange(identity, new AccountTechnicalConnection { AccountId = otherAccount.Id,
                    ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId });
                await db.SaveChangesAsync();
                db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                    AccountTechnicalConnectionId = identity.Id, BusinessApplicationConnectorId = linkedDefinition.Id });
                var permissions = new List<TechnicalPermission>();
                TechnicalRole? physicalRole = null;
                foreach (var definition in new[] { linkedDefinition, unlinkedDefinition })
                {
                    var resource = new TechnicalAccessResource { Code = "SCOPE-" + definition.Id,
                        TechnicalConnectionId = connector.TechnicalConnectionId,
                        BusinessApplicationId = definition.BusinessApplicationId, ExternalReference = "grupo-" + definition.Id };
                    db.Add(resource);
                    await db.SaveChangesAsync();
                    if (roleTarget && definition == unlinkedDefinition)
                    {
                        physicalRole = new TechnicalRole { Code = "ROL-SOBRANTE", Name = "Rol físico sobrante",
                            BusinessApplicationId = application.Id, ConnectorId = connector.Id,
                            TechnicalAccessResourceId = resource.Id, Status = "Inactive",
                            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement };
                        db.Add(physicalRole);
                        await db.SaveChangesAsync();
                        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                            db.Add(new TechnicalRoleOperation { TechnicalRoleId = physicalRole.Id,
                                OperationType = operation, ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited });
                        continue;
                    }
                    var permission = new TechnicalPermission { Code = "SCOPE-" + definition.Id, Name = "Acceso " + definition.Id,
                        BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = connector.Id,
                        TechnicalAccessResourceId = resource.Id,
                        Status = definition == linkedDefinition || newExpectedAccess || expectedWithoutRecipient ? "Active" : "Inactive" };
                    db.Add(permission);
                    await db.SaveChangesAsync();
                    permissions.Add(permission);
                    foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                        db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id,
                            OperationType = operation, ExecutionMode = "InheritConnector" });
                }
                if (sharedResource)
                    db.Add(new TechnicalPermission { Code = "COMPARTIDO", Name = "Destino físico compartido",
                        BusinessApplicationId = application.Id, ConnectorId = otherConnector.Id,
                        TechnicalAccessResourceId = permissions[1].TechnicalAccessResourceId });
                var directExpiry = DateTimeOffset.UtcNow.AddDays(5);
                if (directAuthorization)
                    await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(account.Id,
                        (await db.ApplicationConnectorAccountRecipients.SingleAsync()).Id, permissions[0].Id, true,
                        [TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.Manual,
                            "autorizacion-directa", "Autorización original", validUntil: directExpiry)], "ORIGINAL");
                else
                {
                    db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id,
                        TechnicalPermissionId = permissions[0].Id });
                    db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id,
                        ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
                }
                foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                    db.Add(new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = operation,
                        ExecutionMode = "Automatic", CommandTemplate = Command(operation == "Query" ? queryMode
                            : operation == "Verify" ? "verify-true" : "success"), MaxRetries = 1,
                        IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor });
                if (expectedWithoutRecipient)
                    db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id,
                        TechnicalPermissionId = permissions[1].Id });
                await db.SaveChangesAsync();
                if (capturedObservation)
                {
                    await new TechnicalAccessAssignmentStateService(db).RecordObservedPermissionStateAsync(
                        account.Id, permissions[0].Id, true, TechnicalAccessAssignmentSourceContext.Observation(
                            TechnicalAccessAssignmentSourceTypes.Connector, $"Connector:{connector.Code}", "Captura anterior"));
                    await db.SaveChangesAsync();
                }
                var audit = new IdentityTestAuditWriter();
                var queue = new ExecutionQueueService(db);
                var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
                    new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit, queue);
                var impact = new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db), null!, recipients);
                var request = new AccessImpactRequest(Reason: "Sincronizar el alcance elegido", SynchronizePhysicalState: true,
                    SynchronizationSelection: new(applicationScope, [account.PublicId]));
                AccessImpactResultDto? planned;
                if (concurrentRequests)
                {
                    var barrier = new SynchronizationRegistrationBarrier();
                    async Task<AccessImpactResultDto?> RegisterAsync()
                    {
                        await using var concurrentDb = new SataxisDbContext(
                            new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(barrier).Options);
                        var access = new ApplicationConnectorAccountRecipientAccessService(concurrentDb,
                            new EffectiveAccessCalculationService(concurrentDb), new AccessGovernancePolicyService(concurrentDb),
                            audit, new ExecutionQueueService(concurrentDb));
                        return await new AccessImpactService(concurrentDb, audit,
                            new EffectiveAccessCalculationService(concurrentDb), null!, access)
                            .ReconcilePersonAccessByInternalIdAsync(person.Id, request);
                    }
                    var results = await Task.WhenAll(RegisterAsync(), RegisterAsync());
                    planned = Assert.Single(results.Where(x => x!.Reconciliation!.GeneratedTasks > 0));
                    Assert.Equal("NeedsAttention", Assert.Single(results.Where(x => x != planned))!.Reconciliation!.Outcome);
                }
                else planned = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id, request);
                var expanded = applicationScope == "ConnectorApplications";
                Assert.Equal(expanded ? 2 : 1, planned!.Reconciliation!.GeneratedTasks);
                Assert.False(File.Exists(log));
                Assert.Empty(await db.CertificationItems.ToArrayAsync());
                Assert.Equal(capturedObservation || directAuthorization ? 1 : 0, await db.AccountTechnicalPermissionAssignments.CountAsync());
                Assert.Single(await db.ApplicationConnectorAccountRecipients.ToArrayAsync());
                var tasks = await db.AccessRemediationTasks.ToArrayAsync();
                Assert.All(tasks, task => { Assert.Equal(account.Id, task.AccountId); Assert.Equal(connector.Id, task.ConnectorId); });
                Assert.Equal("NeedsAttention", (await impact.ReconcilePersonAccessByInternalIdAsync(person.Id, request))!.Reconciliation!.Outcome);
                var invalidRequest = request with { SynchronizationSelection = new(applicationScope, [Guid.NewGuid()]) };
                await Assert.ThrowsAsync<InvalidOperationException>(() => impact.ReconcilePersonAccessByInternalIdAsync(person.Id, invalidRequest));
                if (!expanded)
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                    var authority = await ExplicitAccessSynchronizationAuthority.FindAsync(db, tasks[0], CancellationToken.None);
                    Assert.NotNull(authority);
                    // Otra conexión debe publicar progreso mientras la transacción de negocio sigue abierta.
                    await using var operational = fixture.CreateContext();
                    operational.Database.SetCommandTimeout(5);
                    var originId = authority.Value.OriginId;
                    Assert.Equal(1, await operational.ExecutionQueueItems.Where(x => x.Id == originId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ProgressMessage, "Progreso independiente")));
                    await transaction.RollbackAsync();
                }
                var dispatcher = new ExecutionQueueJobDispatcher(
                    [new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!)],
                    new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
                for (var i = 0; i < (expanded ? 3 : 2); i++)
                {
                    var claimed = Assert.IsType<ExecutionQueueItemDto>(
                        await queue.ClaimNextAsync("alcance", TimeSpan.FromMinutes(10)));
                    var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == claimed.EntityId);
                    Assert.DoesNotContain("PermissionRevoke", task.RemediationType);
                    Assert.DoesNotContain("PermissionGrant", task.RemediationType);
                    var completion = await dispatcher.ProcessAsync(claimed, new IdentityTestRuntime(), CancellationToken.None);
                    var shouldFail = i > 0 && (queryMode == "fail"
                        || (sharedResource || expectedWithoutRecipient) && task.BusinessApplicationId == application.Id);
                    Assert.True(shouldFail != completion.Success,
                        $"Consulta {i}: {completion.ErrorMessage}; {completion.ResultJson}");
                    if (sharedResource && task.BusinessApplicationId == application.Id)
                    {
                        Assert.Contains(permissions[1].Code, completion.ErrorMessage);
                        Assert.Contains("referencias compartidas", completion.ErrorMessage);
                    }
                    if (expectedWithoutRecipient && task.BusinessApplicationId == application.Id)
                    {
                        Assert.Equal(AccessRemediationFailureCodes.AccountRecipientRequired, completion.ErrorCode);
                        Assert.False(completion.Retryable);
                        using var failure = JsonDocument.Parse(completion.ResultJson);
                        Assert.Contains("Cuenta receptora", failure.RootElement.GetProperty("message").GetString());
                        Assert.False(failure.RootElement.GetProperty("externalMutationStarted").GetBoolean());
                    }
                    await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "alcance", completion);
                }
                Assert.Equal(1, File.ReadAllLines(log).Count(x => x == "resolve"));
                Assert.Equal(expanded ? 2 : 1, File.ReadAllLines(log).Count(x => x == queryMode));
                if (directAuthorization)
                {
                    var source = Assert.Single(await db.AccountTechnicalPermissionAssignmentSources
                        .Where(x => x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification).ToArrayAsync());
                    Assert.Equal("Manual", source.SourceType); Assert.Equal("autorizacion-directa", source.SourceReference);
                    Assert.Null(source.ClosedAt); Assert.Equal(directExpiry, source.ValidUntil);
                }
                var revoke = await db.AccessRemediationTasks.SingleOrDefaultAsync(x => x.RemediationType == "GovernedPermissionRevoke"
                    || x.RemediationType == "GovernedRoleRevoke");
                var expectsRevoke = expanded && queryMode == "query-present" && !sharedResource && !expectedWithoutRecipient;
                Assert.Equal(expectsRevoke, revoke is not null);
                if (revoke is not null)
                {
                    Assert.Null(revoke.CertificationItemId);
                    Assert.Null(revoke.AccessDeviationId);
                    Assert.Null(revoke.ApplicationConnectorAccountRecipientId);
                    if (roleTarget) Assert.Equal(physicalRole!.Id, revoke.TechnicalRoleId);
                    else Assert.Equal(permissions[1].Id, revoke.TechnicalPermissionId);
                    Assert.True(await ObservedAccessRevocationAuthority.IsValidAsync(db, revoke, CancellationToken.None));
                    var queryEvidence = await db.PlatformAccessChangeEvidence.Where(x => x.Operation == "Query"
                            && x.TechnicalRoleId == revoke.TechnicalRoleId && x.TechnicalPermissionId == revoke.TechnicalPermissionId)
                        .OrderByDescending(x => x.Id).FirstAsync();
                    var originalResult = queryEvidence.ResultJson;
                    queryEvidence.ResultJson = JsonSerializer.Serialize(new { Executed = true,
                        StructuredOutputJson = "{\"permissionPresent\":true,\"isDirectMember\":false}" });
                    await db.SaveChangesAsync();
                    Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db, revoke, CancellationToken.None));
                    queryEvidence.ResultJson = originalResult;
                    await db.SaveChangesAsync();
                    var currentIdentity = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == identity.Id);
                    var externalId = currentIdentity.ExternalAccountId;
                    currentIdentity.ExternalAccountId = "OTRA-IDENTIDAD";
                    await db.SaveChangesAsync();
                    Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db, revoke, CancellationToken.None));
                    currentIdentity.ExternalAccountId = externalId;
                    var resourceId = physicalRole?.TechnicalAccessResourceId ?? permissions[1].TechnicalAccessResourceId;
                    var resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId);
                    var reference = resource.ExternalReference;
                    resource.ExternalReference = "OTRO-RECURSO";
                    await db.SaveChangesAsync();
                    Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db, revoke, CancellationToken.None));
                    resource.ExternalReference = reference;
                    var originalScope = resource.ExternalScope;
                    resource.ExternalScope = "OTRO-AMBITO";
                    await db.SaveChangesAsync();
                    Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db, revoke, CancellationToken.None));
                    resource.ExternalScope = originalScope;
                    if (newExpectedAccess)
                        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id,
                            TechnicalPermissionId = permissions[1].Id });
                    await db.SaveChangesAsync();
                    var claimed = Assert.IsType<ExecutionQueueItemDto>(
                        await queue.ClaimNextAsync("alcance", TimeSpan.FromMinutes(10)));
                    Assert.Equal(revoke.Id, claimed.EntityId);
                    var completion = await dispatcher.ProcessAsync(claimed, new IdentityTestRuntime(), CancellationToken.None);
                    if (!newExpectedAccess) Assert.True(completion.Success, completion.ErrorMessage + completion.ResultJson);
                    await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "alcance", completion);
                    if (newExpectedAccess) Assert.DoesNotContain("success", File.ReadAllLines(log));
                    else Assert.Contains("success", File.ReadAllLines(log));
                }
                else Assert.DoesNotContain("success", File.ReadAllLines(log));
                Assert.Equal(queryMode == "query-absent" ? 1 : 0,
                    await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == "GovernedPermissionGrant"));
                if (queryMode == "query-absent")
                {
                    var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("alcance", TimeSpan.FromMinutes(10)));
                    var grant = await db.AccessRemediationTasks.SingleAsync(x => x.Id == claimed.EntityId);
                    Assert.Equal("GovernedPermissionGrant", grant.RemediationType);
                    Assert.NotNull(grant.ApplicationConnectorAccountRecipientId);
                    var completion = await dispatcher.ProcessAsync(claimed, new IdentityTestRuntime(), CancellationToken.None);
                    Assert.True(completion.Success, completion.ErrorMessage + completion.ResultJson);
                    await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "alcance", completion);
                    Assert.Contains("success", File.ReadAllLines(log));
                }
                Assert.Single(await db.ApplicationConnectorAccountRecipients.ToArrayAsync());
            }
        }
        finally { if (File.Exists(log)) File.Delete(log); }
    }

    private sealed class SynchronizationRegistrationBarrier : DbCommandInterceptor
    {
        private int _arrivals;
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SATAxis.ExecutionQueue.ModelRegistration", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _bothArrived.TrySetResult();
                await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return result;
        }
    }
}
