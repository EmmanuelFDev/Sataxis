using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Obtiene las reglas vigentes sin registrar solicitudes ni efectos.</summary>
public static class OperationReasonPolicyResolver
{
    internal static async Task<OperationReasonRequirements> ResolveAsync(
        SataxisDbContext db,
        IReadOnlyList<ModelChangePolicyScope> scopes,
        bool operationRequiresReason,
        CancellationToken cancellationToken)
    {
        var canonical = scopes.Select(scope => ModelBusinessActionScopes.Resolve(scope)).Distinct().ToArray();
        if (canonical.Length == 0)
            throw new ArgumentException("Debe indicar al menos una intención de operación.", nameof(scopes));

        var (generalMode, version) = await ReadGeneralAsync(db, cancellationToken);
        var intentions = new List<OperationReasonIntentionSnapshot>(canonical.Length);
        foreach (var scope in canonical)
        {
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, scope.EntityType, scope.OperationType, cancellationToken);
            var resolution = OperationReasonRules.Resolve(generalMode, policy.ReasonMode,
                policy.RequiredApprovalCount > 0, operationRequiresReason);
            intentions.Add(new(scope, policy.PolicyId, policy.PolicyRowVersion, policy.ReasonMode,
                generalMode, version, resolution));
        }
        return new(OperationReasonRules.MostDemanding(intentions.Select(value => value.Resolution)), intentions);
    }

    public static async Task<OperationReasonMode> ResolveGeneralAsync(SataxisDbContext db, CancellationToken cancellationToken)
        => (await ReadGeneralAsync(db, cancellationToken)).Mode;

    private static async Task<(OperationReasonMode Mode, string? Version)> ReadGeneralAsync(
        SataxisDbContext db, CancellationToken cancellationToken)
    {
        var parameter = await db.SystemParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(value => !value.IsDeleted && value.Key == GovernanceParameterKeys.OperationReasonMode)
            .OrderByDescending(value => value.UpdatedAt ?? value.CreatedAt)
            .Select(value => new { value.Value, value.RowVersion })
            .FirstOrDefaultAsync(cancellationToken);
        var generalMode = OperationReasonRules.ParseGeneralMode(parameter?.Value);

        var version = parameter is null ? null : Convert.ToBase64String(parameter.RowVersion);
        return (generalMode, version);
    }
}
