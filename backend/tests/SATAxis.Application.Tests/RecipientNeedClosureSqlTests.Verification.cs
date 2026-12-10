using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(false, "Absent")]
    [InlineData(true, "Absent")]
    [InlineData(false, "Present")]
    [InlineData(true, "Present")]
    [InlineData(false, "CurrentNeed")]
    [InlineData(true, "CurrentNeed")]
    [InlineData(false, "FutureNeed")]
    [InlineData(true, "FutureNeed")]
    [InlineData(false, "Inactive")]
    [InlineData(true, "Inactive")]
    [InlineData(false, "Deleted")]
    [InlineData(true, "Deleted")]
    [InlineData(false, "PreviouslyPresent")]
    [InlineData(true, "PreviouslyPresent")]
    public async Task MissingPhysicalEvidenceIsQueriedAndClosureRevalidatesTheWholeRecipient(bool role, string situation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId
            : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        var sibling = await AddUnobservedSqlTargetAsync(db, seed, role, mechanism, situation);
        if (situation == "PreviouslyPresent")
        {
            if (role)
            {
                var state = await db.AccountTechnicalRoleAssignments.SingleAsync(x => x.TechnicalRoleId == sibling.AccessId);
                state.ObservedState = TechnicalAccessAssignmentStates.Absent; state.AssignedAt = DateTimeOffset.UtcNow.AddDays(-1);
                state.LastObservedAt = DateTimeOffset.UtcNow;
            }
            else
            {
                var state = await db.AccountTechnicalPermissionAssignments.SingleAsync(x => x.TechnicalPermissionId == sibling.AccessId);
                state.ObservedState = TechnicalAccessAssignmentStates.Absent; state.GrantedAt = DateTimeOffset.UtcNow.AddDays(-1);
                state.LastObservedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync();
        }
        if (situation == "Present")
            await db.Database.ExecuteSqlRawAsync("ALTER ROLE [" + sibling.NativeRole + "] ADD MEMBER [cuenta_cierre];");
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        var query = Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
        Assert.Equal(sibling.AccessId, role ? query.TechnicalRoleId : query.TechnicalPermissionId);
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
        var queued = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == query.Id && x.EntityType == nameof(AccessRemediationTask));
        Assert.Equal(ExecutionOperationTypes.Query, queued.OperationType);
        Assert.Equal(1, queued.MaxAttempts);
        Assert.Null(await new PolicyAccessReconciliationExecutionScopeService(db).ValidateAsync(query, seed.PersonId, "Query", default));
        Assert.NotNull(await new PolicyAccessReconciliationExecutionScopeService(db).ValidateAsync(query, seed.PersonId, "Grant", default));
        Assert.NotNull(await new PolicyAccessReconciliationExecutionScopeService(db).ValidateAsync(query, seed.PersonId, "Revoke", default));
        if (situation is "CurrentNeed" or "FutureNeed")
            await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(situation == "CurrentNeed" ? -1 : 1));
        var result = await RunClosureQueryAsync(db, query.Id);
        Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ErrorMessage + " " + result.ResultJson);
        db.ChangeTracker.Clear();
        Assert.Equal(situation is "Absent" or "Inactive" or "Deleted" or "PreviouslyPresent",
            await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        var observed = role ? await db.AccountTechnicalRoleAssignments.Where(x => x.TechnicalRoleId == sibling.AccessId).Select(x => x.ObservedState).SingleAsync()
            : await db.AccountTechnicalPermissionAssignments.Where(x => x.TechnicalPermissionId == sibling.AccessId).Select(x => x.ObservedState).SingleAsync();
        Assert.Equal(situation == "Present" ? TechnicalAccessAssignmentStates.Present : TechnicalAccessAssignmentStates.Absent, observed);
        var proofs = await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == query.Id).ToArrayAsync();
        Assert.NotEmpty(proofs);
        Assert.All(proofs, evidence =>
        {
            Assert.Equal(TechnicalPermissionOperationTypes.Query, evidence.Operation);
            using var data = System.Text.Json.JsonDocument.Parse(evidence.ResultJson);
            Assert.True(data.RootElement.GetProperty("ObservationPerformed").GetBoolean());
            Assert.False(data.RootElement.GetProperty("Executed").GetBoolean());
        });
        Assert.Equal(situation == "Present" ? 1 : 0, await CountSqlTargetMembershipAsync(db, sibling.NativeRole));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedClosureQueryKeepsRecipientAndDoesNotStartAnotherQueryLoop(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId
            : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        var sibling = await AddUnobservedSqlTargetAsync(db, seed, role, mechanism);
        if (!role) (await db.TechnicalPermissionOperations.SingleAsync()).ExecutionMode = TechnicalPermissionExecutionModes.Unavailable;
        await db.SaveChangesAsync();
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        var query = await db.AccessRemediationTasks.SingleAsync(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification);
        if (role)
        {
            // Los Roles sólo admiten Automatic en su operación. Se simula un
            // Conector desactivado después del despacho, sin violar ese contrato.
            (await db.Connectors.SingleAsync()).Status = "Inactive";
            await db.SaveChangesAsync();
        }
        var result = await RunClosureQueryAsync(db, query.Id);
        Assert.Equal(AccessRemediationStatuses.Failed, result.Status);
        for (var i = 0; i < 3; i++) Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.Equal(0, await CountSqlTargetMembershipAsync(db, sibling.NativeRole));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeveralApplicationsOnOneConnectionFinishTheirMissingQueriesWithoutSynchronization(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var first = await SeedAsync(db, role, nativeSql: true);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId
            : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        var second = await AddSharedConnectionRecipientAsync(db, first);
        await AddUnobservedSqlTargetAsync(db, first, role, mechanism);
        await AddUnobservedSqlTargetAsync(db, second, !role, mechanism);
        // Una sola reevaluación encuentra ambos receptores. Cada consulta conserva
        // su destino exacto y el último cierre libera los retiros anteriores.
        await Service(db).CompleteRetirementByInternalIdAsync(first.TaskId);
        await Service(db).CompleteRetirementByInternalIdAsync(second.TaskId);
        var queries = await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(queries);
        for (var index = 0; index < queries.Length; index++)
        {
            var result = await RunClosureQueryAsync(db, queries[index]);
            Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ErrorMessage + " " + result.ResultJson);
        }
        // El último callback puede haber preparado la consulta del segundo vínculo
        // cuando el primero todavía reservaba la conexión.
        var remaining = await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification
            && x.Status == AccessRemediationStatuses.PendingExecution).Select(x => x.Id).ToArrayAsync();
        foreach (var id in remaining)
        {
            var result = await RunClosureQueryAsync(db, id);
            Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ErrorMessage + " " + result.ResultJson);
        }
        Assert.Equal(2, await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().CountAsync(x => x.IsDeleted));
        Assert.Equal(2, await db.AccessRemediationTasks.CountAsync(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification));
    }

    [Fact]
    public void QueryScopeDoesNotAuthorizeWritesOrOtherAccountsOrTargets()
    {
        var scope = new PolicyAccessReconciliationScope([], [11], [12], AccountIds: [21],
            GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
        Assert.True(scope.AllowsPhysicalOperation(21, 11, null, "Query"));
        Assert.True(scope.AllowsPhysicalOperation(21, null, 12, "Query"));
        Assert.False(scope.AllowsPhysicalOperation(22, 11, null, "Query"));
        Assert.False(scope.AllowsPhysicalOperation(21, 13, null, "Query"));
        Assert.False(scope.AllowsPhysicalOperation(21, 11, null, "Grant"));
        Assert.False(scope.AllowsPhysicalOperation(21, null, 12, "Revoke"));
    }

    private static async Task<AutomatedRemediationResultDto> RunClosureQueryAsync(SataxisDbContext db, long taskId)
    {
        var job = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == taskId && x.EntityType == nameof(AccessRemediationTask));
        job.Status = ExecutionQueueStatuses.Running; job.Attempts = 1;
        job.LockedByWorkerName = "worker-consulta-cierre"; job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!, Service(db));
        var result = Assert.IsType<AutomatedRemediationResultDto>(await executor.ExecuteAccessRemediationTaskByInternalIdAsync(taskId,
            new(IsDryRun: false, InternalExecutionQueueItemId: job.Id, ExecutionQueueWorkerName: "worker-consulta-cierre")));
        await ClosureQueue(db).CompleteOwnedByInternalIdAsync(job.Id, "worker-consulta-cierre",
            new(result.Status == AccessRemediationStatuses.Verified, result.ResultJson, result.ErrorMessage));
        return result;
    }

    private static async Task<(long AccessId, string NativeRole)> AddUnobservedSqlTargetAsync(SataxisDbContext db, Seed owner,
        bool role, Guid? mechanism, string situation = "Absent")
    {
        var target = await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == db.ApplicationConnectorAccountRecipients
            .Where(link => link.Id == owner.RecipientId).Select(link => link.BusinessApplicationConnectorId).Single());
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == owner.RelationId);
        var name = "rol_pendiente_" + Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlRawAsync("CREATE ROLE [" + name + "];");
        var resource = new TechnicalAccessResource { Code = "RES-" + name, BusinessApplicationId = target.BusinessApplicationId,
            TechnicalConnectionId = relation.TechnicalConnectionId, ExternalReference = name, ExternalReferenceType = "SqlDatabaseRole" };
        db.Add(resource); await db.SaveChangesAsync();
        long id;
        if (role)
        {
            var access = new TechnicalRole { Code = "ROL-" + name, Name = "Rol sin observación", BusinessApplicationId = target.BusinessApplicationId,
                ConnectorId = relation.ConnectorId, TechnicalAccessResourceId = resource.Id, Action = "SqlDatabaseRole", AccessMechanismId = mechanism,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                Status = situation == "Inactive" ? "Inactive" : "Active", IsDeleted = situation == "Deleted" };
            db.Add(access); await db.SaveChangesAsync(); id = access.Id;
            db.Add(new TechnicalRoleOperation { TechnicalRoleId = id, OperationType = "Query",
                ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override, ExecutionMode = "Automatic" });
        }
        else
        {
            var access = new TechnicalPermission { Code = "PER-" + name, Name = "Permiso sin observación", BusinessApplicationId = target.BusinessApplicationId,
                ConnectorId = relation.ConnectorId, TechnicalAccessResourceId = resource.Id, Action = "SqlDatabaseRole", AccessMechanismId = mechanism,
                Status = situation == "Inactive" ? "Inactive" : "Active", IsDeleted = situation == "Deleted" };
            db.Add(access); await db.SaveChangesAsync(); id = access.Id;
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = id, OperationType = "Query", ExecutionMode = "Automatic" });
        }
        if (role) db.Add(new AccountTechnicalRoleAssignment { AccountId = relation.AccountId,
            ApplicationConnectorAccountRecipientId = owner.RecipientId, TechnicalRoleId = id });
        else db.Add(new AccountTechnicalPermissionAssignment { AccountId = relation.AccountId,
            ApplicationConnectorAccountRecipientId = owner.RecipientId, TechnicalPermissionId = id });
        await db.SaveChangesAsync();
        return (id, name);
    }

    private static async Task<int> CountSqlTargetMembershipAsync(SataxisDbContext db, string nativeRole)
    {
        await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id WHERE r.name=@role", connection);
        command.Parameters.AddWithValue("@role", nativeRole);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
