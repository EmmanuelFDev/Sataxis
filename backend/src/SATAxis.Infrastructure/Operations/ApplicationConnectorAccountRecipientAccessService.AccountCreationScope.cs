using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private static bool IsIndependentAccountPlan(InternalCreatePersonAccountsRequest plan)
        => plan.RequirementResolution is null && !plan.PreparationTaskId.HasValue;

    private async Task<PolicyAccessReconciliationScope> ReadAccountCreationScopeAsync(long personId, InternalCreatePersonAccountsRequest plan, CancellationToken ct)
    {
        var roles = new HashSet<long>(); var permissions = new HashSet<long>();
        if (!plan.PrepareOnly)
        {
            var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, ct)
                ?? throw new InvalidOperationException("No se pudo congelar el acceso del plan de Cuentas.");
            foreach (var account in plan.Accounts)
                foreach (var target in account.Recipients)
                {
                    var pair = await _db.BusinessApplicationConnectors.AsNoTracking().SingleAsync(row => row.Id == target.BusinessApplicationConnectorId && !row.IsDeleted, ct);
                    var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, pair.BusinessApplicationId,
                        account.TechnicalPlatformId, pair.ConnectorId, account.ExistingAccountId, TechnicalPermissionOperationTypes.Grant, ct);
                    roles.UnionWith(expected.Roles.Keys); permissions.UnionWith(expected.Permissions.Keys);
                }
        }
        return await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(new([], roles.ToArray(), permissions.ToArray(),
            AccountIds: plan.Accounts.Select(account => account.ExistingAccountId).OfType<long>().Distinct().ToArray(),
            GrantTechnicalRoleIds: roles.ToArray(), GrantTechnicalPermissionIds: permissions.ToArray(),
            RemovedTechnicalRoleIds: [], RemovedTechnicalPermissionIds: []), ct);
    }

    private async Task<bool> AccountCreationNeedsContinuationAsync(InternalCreatePersonAccountsRequest plan, PolicyAccessReconciliationScope scope, CancellationToken ct)
    {
        if (scope.HasTechnicalTargets || plan.Accounts.Any(account => !account.ExistingAccountId.HasValue)) return true;
        foreach (var account in plan.Accounts)
            foreach (var target in account.Recipients)
            {
                var connectorId = await _db.BusinessApplicationConnectors.Where(pair => pair.Id == target.BusinessApplicationConnectorId)
                    .Select(pair => pair.ConnectorId).SingleAsync(ct);
                if (!await _db.AccountTechnicalConnections.AnyAsync(identity => !identity.IsDeleted && identity.AccountId == account.ExistingAccountId
                        && identity.ConnectorId == connectorId && identity.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.PendingResolution, ct)) return true;
            }
        return false;
    }

    private async Task CaptureAccountCreationScopeAsync(long taskId, long personId, PolicyAccessReconciliationScope scope, CancellationToken ct)
    {
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == taskId && !row.IsDeleted, ct);
        snapshot.ApplicationCheckpointJson = await TemporalAccessDestinationBinding.CaptureResultAsync(_db,
            new PolicyAccessReconciliationCheckpoint(nameof(Person), personId,
                new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope }).Write(snapshot.ApplicationCheckpointJson ?? "{}"), ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task BindAccountCreationScopeAsync(long? taskId, long personId, Account[] accounts, CancellationToken ct)
    {
        if (!taskId.HasValue) return;
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == taskId.Value && !row.IsDeleted, ct);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
        if (checkpoint is null) return;
        if (checkpoint.EntityType != nameof(Person) || checkpoint.EntityId != personId || checkpoint.PersonScopes.Count != 1
            || !checkpoint.PersonScopes.TryGetValue(personId, out var scope) || accounts.Any(account => account.PersonId != personId)
            || scope.AccountIds is null || scope.AccountIds.Except(accounts.Select(account => account.Id)).Any())
            throw new InvalidOperationException("Las Cuentas creadas no conservan el alcance del plan aprobado.");
        snapshot.ApplicationCheckpointJson = (checkpoint with { PersonScopes = new Dictionary<long, PolicyAccessReconciliationScope>
            { [personId] = scope with { AccountIds = accounts.Select(account => account.Id).Distinct().ToArray() } } })
            .Write(snapshot.ApplicationCheckpointJson!);
        await _db.SaveChangesAsync(ct);
    }
}
