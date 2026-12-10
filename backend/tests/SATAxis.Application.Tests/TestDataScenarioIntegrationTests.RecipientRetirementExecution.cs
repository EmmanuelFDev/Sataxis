using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerTheory]
    [InlineData("NeverQueued")]
    [InlineData("QueueNotStarted")]
    [InlineData("FailedBeforePlatform")]
    [InlineData("CancelledBeforePlatform")]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementAllowsSafelyCancelledRoleAndPermissionHistorySql(string history)
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(true, cancelledHistory: history);

    [LiveSqlServerTheory]
    [InlineData("FailedHistory")]
    [InlineData("CancelledUnknownAttempt")]
    [InlineData("MutationEvenWithoutAttempt")]
    [InlineData("MalformedResult")]
    [InlineData("TaskExecuted")]
    [InlineData("TaskMutation")]
    [InlineData("RunningQueue")]
    [InlineData("DescendantMutation")]
    [InlineData("DeletedUnknownQueue")]
    [InlineData("DryRunSuccessor")]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementBlocksUncertainCancelledRoleAndPermissionHistorySql(string history)
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(true, cancelledHistory: history);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementExecutesRoleAndPermissionRevokesAgainstIsolatedSql()
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(retireRecipient: true);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RemovedCompositeTargetsPreserveHistoryAndExecutePhysicalRevocationsSql()
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(retireRecipient: false);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task InactiveHistoricalTargetsStillExecutePhysicalRevocationsSql()
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(retireRecipient: false, deactivateTargets: true);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementRejectsChangedExternalScopeBeforeExecutingSql()
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(retireRecipient: true, changedIdentityField: "Scope");

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementRejectsChangedExternalIdentityTypeBeforeExecutingSql()
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(retireRecipient: true, changedIdentityField: "IdType");

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementRejectsSharingAddedWhileWaitingBeforeAnyPhysicalWriteSql()
        => ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(retireRecipient: true, addSharingWhileWaiting: true);

    private static Task ExecuteHistoricalRevocationsAgainstIsolatedSqlAsync(bool retireRecipient, bool deactivateTargets = false,
        string? changedIdentityField = null, bool addSharingWhileWaiting = false, string? cancelledHistory = null)
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var connectionString = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            Assert.StartsWith("SATAxisDemoOriginTest_", connectionString.InitialCatalog);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE dbo.ApplicationUserRoles (
                    UserName nvarchar(128) NOT NULL, ApplicationCode nvarchar(128) NOT NULL,
                    RoleCode nvarchar(128) NOT NULL, Status nvarchar(32) NOT NULL,
                    CONSTRAINT PK_ApplicationUserRoles PRIMARY KEY (UserName, ApplicationCode, RoleCode));
                INSERT dbo.ApplicationUserRoles VALUES
                    (N'SATX_RETIRE_USER', N'APP-RETIRE', N'ROLE-RETIRE', N'Active'),
                    (N'SATX_RETIRE_USER', N'APP-RETIRE', N'PERMISSION-RETIRE', N'Active'),
                    (N'SATX_OTHER_USER', N'APP-RETIRE', N'ROLE-RETIRE', N'Active');
                """);
            var platform = new TechnicalPlatform { Code = "PLATFORM-RETIRE", Name = "Plataforma SQL aislada", Type = TechnicalConnectionTypes.SqlServer,
                Status = "Active" };
            var application = new BusinessApplication { Code = "APP-RETIRE", Name = "Aplicación de retiro SQL", Status = "Active" };
            var person = new Person { EmployeeNumber = "RETIRE-PERSON", FirstName = "Persona", LastName = "Retiro", EmploymentStatus = "Active" };
            db.AddRange(platform, application, person);
            await db.SaveChangesAsync();
            // Query/Verify deben devolver también la ausencia de forma explícita.
            const string query = "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.ApplicationUserRoles WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode AND Status=N'Active') THEN 1 ELSE 0 END";
            var configuration = new Dictionary<string, object?>
            {
                ["sqlServer"] = connectionString.DataSource, ["sqlDatabase"] = connectionString.InitialCatalog,
                ["sqlIntegratedSecurity"] = true, ["sqlEncrypt"] = false, ["sqlTrustServerCertificate"] = true,
                ["applicationCode"] = application.Code, ["sqlRoleTable"] = "ApplicationUserRoles",
                ["queryCommandTemplate"] = query, ["verificationCommandTemplate"] = query,
                ["grantCommandTemplate"] = "UPDATE dbo.ApplicationUserRoles SET Status=N'Active' WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode",
                ["revokeCommandTemplate"] = "UPDATE dbo.ApplicationUserRoles SET Status=N'Revoked' WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode",
                ["rollbackCommandTemplate"] = "UPDATE dbo.ApplicationUserRoles SET Status=N'Active' WHERE UserName=@UserName AND ApplicationCode=@ApplicationCode AND RoleCode=@RoleCode",
                ["sqlCapturePreviousState"] = false
            };
            configuration["accountSource"] = "Custom";
            configuration["lookupByNameCommandTemplate"] = "SELECT UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.ApplicationUserRoles WHERE UserName=@UserName GROUP BY UserName";
            configuration["lookupByExternalIdCommandTemplate"] = "SELECT UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.ApplicationUserRoles WHERE UserName=@ExternalAccountId GROUP BY UserName";
            var technicalConnection = new TechnicalConnection { Code = "CONNECTION-RETIRE", Name = "SQL temporal del retiro",
                Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id, Status = "Active",
                ConfigurationJson = JsonSerializer.Serialize(configuration) };
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "SATX_RETIRE_USER",
                AccountType = "Named", Status = "Active", Source = "Prueba SQL aislada" };
            db.AddRange(technicalConnection, account);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "CONNECTOR-RETIRE", Name = "Conector SQL del retiro",
                TechnicalConnectionId = technicalConnection.Id, Status = "Active", SupportsRemediation = true, ReadOnlyMode = false,
                OperationalConfigurationJson = JsonSerializer.Serialize(configuration) };
            db.Add(connector);
            await db.SaveChangesAsync();
            var accountConnection = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = technicalConnection.Id,
                ExternalAccountId = account.Username, ExternalAccountIdType = "SqlUserName",
                ExternalScope = ConnectorAccountIdentification.From(connector, application.Id).ExternalAccountScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            var roleResource = new TechnicalAccessResource { Code = "RESOURCE-ROLE-RETIRE",
                TechnicalConnectionId = technicalConnection.Id, BusinessApplicationId = application.Id, ResourceType = TechnicalAccessResourceTypes.PlatformRole,
                ExternalReference = "ROLE-RETIRE", ExternalReferenceType = "SqlRoleCode", ExternalScope = string.Empty };
            var permissionResource = new TechnicalAccessResource { Code = "RESOURCE-PERMISSION-RETIRE",
                TechnicalConnectionId = technicalConnection.Id, BusinessApplicationId = application.Id, ResourceType = TechnicalAccessResourceTypes.PlatformRole,
                ExternalReference = "PERMISSION-RETIRE", ExternalReferenceType = "SqlRoleCode", ExternalScope = string.Empty };
            db.AddRange(accountConnection, roleResource, permissionResource);
            await db.SaveChangesAsync();
            {
                foreach (var operationType in new[] { "Query", "Verify", "Revoke" })
                    db.ConnectorOperationConfigurations.Add(new ConnectorOperationConfiguration
                    {
                        ConnectorId = connector.Id, OperationType = operationType,
                        ExecutionMode = TechnicalPermissionExecutionModes.Automatic,
                        CommandTemplate = operationType == "Revoke" ? (string)configuration["revokeCommandTemplate"]! : query
                    });
            }
            await db.SaveChangesAsync();
            var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
            var role = new TechnicalRole { Code = "ROLE-RETIRE", Name = "Rol a retirar", BusinessApplicationId = application.Id,
                Action = "SqlCustomCommand",
                ConnectorId = connector.Id, TechnicalAccessResourceId = roleResource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly, Status = "Active" };
            var permission = new TechnicalPermission { Code = "PERMISSION-RETIRE", Name = "Permiso a retirar", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = permissionResource.Id, Action = "SqlCustomCommand", Status = "Active" };
            db.AddRange(applicationConnector, role, permission);
            await db.SaveChangesAsync();
            foreach (var operationType in new[] { "Query", "Verify", "Revoke" })
                db.TechnicalPermissionOperations.Add(new TechnicalPermissionOperation
                {
                    TechnicalPermissionId = permission.Id, OperationType = operationType,
                    ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector
                });
            await db.SaveChangesAsync();
            var link = new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = accountConnection.Id,
                BusinessApplicationConnectorId = applicationConnector.Id, Status = "Active" };
            db.Add(link);
            await db.SaveChangesAsync();
            var state = new TechnicalAccessAssignmentStateService(db);
            var parent = new TechnicalRole { Code = "HISTORICAL-PARENT", Name = "Rol compuesto anterior",
                MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer, Status = "Active" };
            db.Add(parent);
            await db.SaveChangesAsync();
            var composition = new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = role.Id };
            var membership = new TechnicalRolePermission { TechnicalRoleId = parent.Id, TechnicalPermissionId = permission.Id };
            db.AddRange(composition, membership);
            await db.SaveChangesAsync();
            var history = new[] { TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment, person.PublicId.ToString(),
                "Asignación anterior del Rol compuesto", requestedTechnicalRoleId: parent.Id) };
            await state.RecordVerifiedRoleStateAsync(account.Id, link.Id, role.Id, true, history, "Preparación de fila SQL aislada");
            await state.RecordVerifiedPermissionStateAsync(account.Id, link.Id, permission.Id, true, history, "Preparación de fila SQL aislada");
            await state.SynchronizeRoleJustificationsAsync(account.Id, link.Id, role.Id, [], "Cambio de composición");
            await state.SynchronizePermissionJustificationsAsync(account.Id, link.Id, permission.Id, [], "Cambio de composición");
            db.RemoveRange(composition, membership);
            if (deactivateTargets)
            {
                role.Status = "Inactive";
                permission.Status = "Inactive";
            }
            await db.SaveChangesAsync();
            var calculation = new EffectiveAccessCalculationService(db);
            if (retireRecipient) await ConfigureImmediateAccountRecipientsAsync(db, account.Id);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), new NullAuditWriter());
            var cancelledTasks = Array.Empty<AccessRemediationTask>();
            var historicalQueues = Array.Empty<ExecutionQueueItem>();
            var blockedHistory = cancelledHistory is not null
                && cancelledHistory is not ("NeverQueued" or "QueueNotStarted" or "FailedBeforePlatform" or "CancelledBeforePlatform");
            if (cancelledHistory is not null)
            {
                cancelledTasks =
                [
                    new AccessRemediationTask { TaskNumber = "HISTORY-ROLE", RemediationType = "GovernedRoleRevoke", TechnicalRoleId = role.Id },
                    new AccessRemediationTask { TaskNumber = "HISTORY-PERMISSION", RemediationType = "GovernedPermissionRevoke", TechnicalPermissionId = permission.Id }
                ];
                foreach (var task in cancelledTasks)
                {
                    task.PersonId = person.Id;
                    task.AccountId = account.Id;
                    task.TechnicalPlatformId = platform.Id;
                    task.BusinessApplicationId = application.Id;
                    task.ConnectorId = connector.Id;
                    task.ApplicationConnectorAccountRecipientId = link.Id;
                    task.AccountTechnicalConnectionId = accountConnection.Id;
                    task.Status = cancelledHistory == "FailedHistory" ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Cancelled;
                    task.IsDryRunOnly = false;
                    task.Comment = "Historial de prueba que debe conservarse.";
                    task.ErrorMessage = "Error histórico conservado.";
                    if (cancelledHistory == "TaskExecuted") task.ExecutedAt = DateTimeOffset.UtcNow;
                    if (cancelledHistory is "TaskMutation" or "DryRunSuccessor") task.ResultSummary = "{\"externalMutationStarted\":true}";
                }
                db.AddRange(cancelledTasks);
                await db.SaveChangesAsync();
                if (cancelledHistory == "DryRunSuccessor")
                {
                    foreach (var task in cancelledTasks)
                        db.Add(new AccessRemediationTask
                        {
                            TaskNumber = task.TaskNumber + "-DRYRUN", RemediationType = task.RemediationType,
                            ApplicationConnectorAccountRecipientId = link.Id, AccountId = account.Id,
                            TechnicalRoleId = task.TechnicalRoleId, TechnicalPermissionId = task.TechnicalPermissionId,
                            Status = AccessRemediationStatuses.Verified, IsDryRunOnly = true, VerifiedAt = DateTimeOffset.UtcNow
                        });
                    await db.SaveChangesAsync();
                }
                if (cancelledHistory is not ("NeverQueued" or "FailedHistory" or "TaskExecuted" or "TaskMutation" or "DryRunSuccessor"))
                {
                    historicalQueues = cancelledTasks.Select(task => new ExecutionQueueItem
                    {
                        QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessRemediationExecution,
                        EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                        Status = cancelledHistory == "RunningQueue" ? ExecutionQueueStatuses.Running
                            : cancelledHistory == "FailedBeforePlatform" ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Cancelled,
                        Attempts = cancelledHistory is "QueueNotStarted" or "MutationEvenWithoutAttempt" or "DescendantMutation" ? 0 : 1,
                        ResultJson = cancelledHistory is "FailedBeforePlatform" or "CancelledBeforePlatform" ? "{\"externalMutationStarted\":false}"
                            : cancelledHistory == "MutationEvenWithoutAttempt" ? "{\"externalMutationStarted\":true}"
                            : cancelledHistory == "MalformedResult" ? "no es JSON" : "{}",
                        ErrorMessage = "Error histórico de cola.",
                        IsDeleted = cancelledHistory == "DeletedUnknownQueue"
                    }).ToArray();
                    db.AddRange(historicalQueues);
                    await db.SaveChangesAsync();
                    if (cancelledHistory == "DescendantMutation")
                    {
                        db.Add(new ExecutionQueueItem
                        {
                            QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessRemediationExecution,
                            ParentExecutionQueueItemId = historicalQueues[0].Id,
                            Status = ExecutionQueueStatuses.Cancelled, Attempts = 1,
                            ResultJson = "{\"externalMutationStarted\":true}"
                        });
                        await db.SaveChangesAsync();
                    }
                }
            }
            var beforeRetirementTaskCount = await db.AccessRemediationTasks.CountAsync();
            if (retireRecipient)
            {
                var response = await recipients.UnlinkAsync(person.PublicId, account.PublicId, application.PublicId, connector.PublicId,
                    new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Retirar sólo los dos destinos de esta Cuenta"));
                Assert.Equal(blockedHistory ? UseCaseHttpStatus.Conflict : UseCaseHttpStatus.Ok, response.Status);
                if (blockedHistory)
                {
                    Assert.Contains("revocación", JsonSerializer.SerializeToElement(response.Value).GetProperty("message").GetString()!, StringComparison.OrdinalIgnoreCase);
                    db.ChangeTracker.Clear();
                    var unchanged = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id);
                    Assert.False(unchanged.IsDeleted);
                    Assert.Equal("Active", unchanged.Status);
                    Assert.Equal("{}", unchanged.RetirementSnapshotJson);
                    Assert.Equal(beforeRetirementTaskCount, await db.AccessRemediationTasks.CountAsync());
                    await using var unchangedSql = new SqlConnection(connectionString.ConnectionString);
                    await unchangedSql.OpenAsync();
                    await using var countUnchanged = unchangedSql.CreateCommand();
                    countUnchanged.CommandText = "SELECT COUNT(*) FROM dbo.ApplicationUserRoles WHERE Status=N'Active'";
                    Assert.Equal(3, Convert.ToInt32(await countUnchanged.ExecuteScalarAsync()));
                    return;
                }
            }
            else
            {
                var reconciliation = await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Composición técnica retirada",
                    reconciliationScope: new PolicyAccessReconciliationScope([], [role.Id], [permission.Id], ReconcileRemovedTargets: true));
                Assert.Equal(2, reconciliation.GeneratedTasks);
            }
            var tasks = await db.AccessRemediationTasks.Where(x => x.ApplicationConnectorAccountRecipientId == link.Id
                    && x.Status != AccessRemediationStatuses.Cancelled && x.RemediationType.EndsWith("Revoke"))
                .OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, tasks.Length);
            if (!retireRecipient)
            {
                Assert.All(tasks, task => Assert.Contains($"\"RequestedTechnicalRoleId\":{parent.Id}", task.AssignmentSourcesSnapshotJson));
                Assert.All(tasks, task => Assert.DoesNotContain($"\"RequestedRoleIds\":[{parent.Id}]", task.EffectiveOperationSnapshotJson));
            }
            var executor = new AccessImpactService(db, new NullAuditWriter(), calculation, new PassThroughSecretProtector(), recipients);
            if (addSharingWhileWaiting)
            {
                var otherApplication = new BusinessApplication { Code = "APP-LATE-SHARING", Name = "Aplicación agregada durante la espera", Status = "Active" };
                db.Add(otherApplication);
                await db.SaveChangesAsync();
                var otherApplicationConnector = new BusinessApplicationConnector { BusinessApplicationId = otherApplication.Id,
                    ConnectorId = connector.Id };
                var alias = new TechnicalAccessResource { Code = "RESOURCE-LATE-ALIAS",
                    TechnicalConnectionId = technicalConnection.Id, BusinessApplicationId = otherApplication.Id, ResourceType = roleResource.ResourceType,
                    ExternalReference = roleResource.ExternalReference, ExternalScope = roleResource.ExternalScope };
                db.AddRange(otherApplicationConnector, alias);
                await db.SaveChangesAsync();
            db.Add(new TechnicalRole { Code = "ROLE-LATE-ALIAS", Name = "Rol compartido después del pedido", BusinessApplicationId = otherApplication.Id,
                Action = "SqlCustomCommand",
                    ConnectorId = connector.Id, TechnicalAccessResourceId = alias.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Status = "Active" });
                db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = accountConnection.Id,
                    BusinessApplicationConnectorId = otherApplicationConnector.Id, Status = "Active" });
                await db.SaveChangesAsync();
            }
            if (changedIdentityField is not null)
            {
                var changedConnection = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == accountConnection.Id);
                if (changedIdentityField == "Scope") changedConnection.ExternalScope = "AmbitoAjeno";
                else changedConnection.ExternalAccountIdType = "OtroTipoDeIdentidad";
                await db.SaveChangesAsync();
            }
            if (changedIdentityField is not null || addSharingWhileWaiting)
            {
                foreach (var task in tasks)
                {
                    var rejected = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                        new AutomatedRemediationRequest(IsDryRun: false, ConnectorId: connector.PublicId, Operation: "Revoke"));
                    Assert.NotNull(rejected);
                    Assert.NotEqual(AccessRemediationStatuses.Verified, rejected.Status);
                    Assert.Contains(addSharingWhileWaiting ? "destinos físicos están compartidos" : "relación Cuenta-Aplicación",
                        rejected.ErrorMessage + rejected.ResultJson, StringComparison.OrdinalIgnoreCase);
                }
                await using var unchangedSql = new SqlConnection(connectionString.ConnectionString);
                await unchangedSql.OpenAsync();
                await using var unchanged = unchangedSql.CreateCommand();
                unchanged.CommandText = "SELECT COUNT(*) FROM dbo.ApplicationUserRoles WHERE UserName=N'SATX_RETIRE_USER' AND Status=N'Active'";
                Assert.Equal(2, Convert.ToInt32(await unchanged.ExecuteScalarAsync()));
                db.ChangeTracker.Clear();
                var retained = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id);
                Assert.False(retained.IsDeleted);
                Assert.Equal("Retiring", retained.Status);
                return;
            }
            foreach (var task in tasks)
            {
                Assert.True(task.IsAutomatic, task.EffectiveOperationSnapshotJson);
                Assert.Equal(0, task.RequiredApprovalCount);
                Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
                var result = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                    new AutomatedRemediationRequest(IsDryRun: false, ConnectorId: connector.PublicId, Operation: "Revoke"));
                Assert.NotNull(result);
                Assert.True(result.Status == AccessRemediationStatuses.Verified, JsonSerializer.Serialize(result));
            }
            db.ChangeTracker.Clear();
            // La baja del último acceso retira también el vínculo sin una solicitud manual de retiro.
            Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == link.Id).Select(x => x.IsDeleted).SingleAsync());
            Assert.Equal(TechnicalAccessAssignmentStates.Absent, await db.AccountTechnicalRoleAssignments.Where(x => x.AccountId == account.Id && x.TechnicalRoleId == role.Id).Select(x => x.ObservedState).SingleAsync());
            Assert.Equal(TechnicalAccessAssignmentStates.Absent, await db.AccountTechnicalPermissionAssignments.Where(x => x.AccountId == account.Id && x.TechnicalPermissionId == permission.Id).Select(x => x.ObservedState).SingleAsync());
            await using var sql = new SqlConnection(connectionString.ConnectionString);
            await sql.OpenAsync();
            await using var count = sql.CreateCommand();
            count.CommandText = "SELECT COUNT(*) FROM dbo.ApplicationUserRoles WHERE UserName=N'SATX_RETIRE_USER' AND Status=N'Active'";
            Assert.Equal(0, Convert.ToInt32(await count.ExecuteScalarAsync()));
            count.CommandText = "SELECT COUNT(*) FROM dbo.ApplicationUserRoles WHERE UserName=N'SATX_OTHER_USER' AND Status=N'Active'";
            Assert.Equal(1, Convert.ToInt32(await count.ExecuteScalarAsync()));
            var evidence = await db.PlatformAccessChangeEvidence.Where(x => tasks.Select(t => t.Id).Contains(x.AccessRemediationTaskId ?? 0)).ToArrayAsync();
            Assert.NotEmpty(evidence);
            Assert.All(evidence, x => Assert.Equal(account.Id, x.AccountId));
            if (retireRecipient)
            {
                var replay = await recipients.UnlinkAsync(person.PublicId, account.PublicId, application.PublicId, connector.PublicId,
                    new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Repetir consulta de retiro"));
                Assert.Equal(UseCaseHttpStatus.Ok, replay.Status);
            }
            else
            {
                // La misma tarea debe ser idempotente. Una reconciliación nueva con candidatos
                // retirados representa otra causa y puede solicitar otra consulta al Conector.
                foreach (var task in tasks)
                {
                    var replay = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                        new AutomatedRemediationRequest(IsDryRun: false, ConnectorId: connector.PublicId, Operation: "Revoke"));
                    Assert.Equal(AccessRemediationStatuses.Verified, replay!.Status);
                }
                Assert.Equal(evidence.Length, await db.PlatformAccessChangeEvidence.CountAsync(x => tasks.Select(t => t.Id).Contains(x.AccessRemediationTaskId ?? 0)));
            }
            Assert.Equal(2 + cancelledTasks.Length, await db.AccessRemediationTasks.CountAsync(x => x.ApplicationConnectorAccountRecipientId == link.Id && x.RemediationType.EndsWith("Revoke")));
            foreach (var historical in cancelledTasks)
            {
                var persisted = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == historical.Id);
                Assert.Equal(AccessRemediationStatuses.Cancelled, persisted.Status);
                Assert.Equal(historical.Comment, persisted.Comment);
                Assert.Equal(historical.ErrorMessage, persisted.ErrorMessage);
                Assert.Equal(historical.ResultSummary, persisted.ResultSummary);
                Assert.False(persisted.IsDeleted);
            }
            foreach (var historical in historicalQueues)
            {
                var persisted = await db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == historical.Id);
                Assert.Equal(historical.Status, persisted.Status);
                Assert.Equal(historical.ResultJson, persisted.ResultJson);
                Assert.Equal(historical.ErrorMessage, persisted.ErrorMessage);
            }
        });

}
