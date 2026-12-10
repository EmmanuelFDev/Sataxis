namespace SATAxis.Application.Operations;

/// <summary>
/// Candidatos del cambio de modelo, no evidencia de acceso observado.
/// Un alcance vacío no equivale a una reconciliación completa.
/// Los candidatos Grant son destinos físicos: una lista vacía prohíbe otorgarlos.
/// El valor nulo conserva el contrato de los productores que todavía no distinguen la dirección.
/// </summary>
public sealed record PolicyAccessReconciliationScope(
    IReadOnlyCollection<long> RequestedTechnicalRoleIds,
    IReadOnlyCollection<long> TechnicalRoleIds,
    IReadOnlyCollection<long> TechnicalPermissionIds,
    bool ReconcileRemovedTargets = false,
    IReadOnlyCollection<long>? AccountIds = null,
    IReadOnlyCollection<long>? RemovedRequestedTechnicalRoleIds = null,
    IReadOnlyCollection<long>? RemovedTechnicalPermissionIds = null,
    IReadOnlyCollection<long>? RemovedTechnicalRoleIds = null,
    bool ReconcileAccountSelection = false,
    IReadOnlyCollection<long>? GrantTechnicalRoleIds = null,
    IReadOnlyCollection<long>? GrantTechnicalPermissionIds = null,
    IReadOnlyCollection<AccountAccessSynchronizationTarget>? SynchronizationTargets = null
)
{
    // Evidencia transitoria del productor interno; no se acepta ni se publica como entrada HTTP.
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyCollection<long> ExpiredRoleSourceIds { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyCollection<long> ExpiredPermissionSourceIds { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyCollection<PreparedAccountGrant> PreparedAccounts { get; init; } = [];

    public bool AllowsAccount(long accountId) => AccountIds is null || AccountIds.Contains(accountId);

    public bool AllowsPreparedRecipient(long accountId, long relationshipId, long recipientId)
        => PreparedAccounts.Any(item => item.AccountId == accountId && item.RelationshipId == relationshipId && item.RecipientId == recipientId);

    public static PolicyAccessReconciliationScope Empty { get; } = new([], [], []);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasTechnicalTargets => TechnicalRoleIds.Count > 0 || TechnicalPermissionIds.Count > 0;

    public bool AllowsPhysicalOperation(long accountId, long? technicalRoleId,
        long? technicalPermissionId, string operation, long? recipientId = null)
    {
        if (RequestedTechnicalRoleIds.Count != 0
            || (RemovedRequestedTechnicalRoleIds?.Count ?? 0) != 0)
            throw new InvalidOperationException("El alcance debe conservar destinos físicos antes de ejecutar una tarea.");
        if (accountId <= 0 || technicalRoleId.HasValue == technicalPermissionId.HasValue
            || technicalRoleId is <= 0 || technicalPermissionId is <= 0)
            return false;
        if (!AllowsAccount(accountId) && (!(operation.Equals("Grant", StringComparison.OrdinalIgnoreCase)
            || operation.Equals("Cancel", StringComparison.OrdinalIgnoreCase))
            || !PreparedAccounts.Any(item => item.AccountId == accountId && item.RecipientId == recipientId
                && (technicalRoleId is long roleId && item.RoleIds.Contains(roleId)
                    || technicalPermissionId is long permissionId && item.PermissionIds.Contains(permissionId)))))
            return false;
        var isRole = technicalRoleId.HasValue;
        var target = technicalRoleId ?? technicalPermissionId!.Value;
        var affected = isRole ? TechnicalRoleIds : TechnicalPermissionIds;
        if (!affected.Contains(target)) return false;
        // Cancelar una propuesta obsoleta no ejecuta su operación externa anterior.
        if (operation.Equals("Cancel", StringComparison.OrdinalIgnoreCase)) return true;
        // Consultar un destino acotado no autoriza su otorgamiento ni revocación.
        if (operation.Equals("Query", StringComparison.OrdinalIgnoreCase)) return true;
        if (operation.Equals("Grant", StringComparison.OrdinalIgnoreCase))
        {
            var granted = isRole ? GrantTechnicalRoleIds : GrantTechnicalPermissionIds;
            return granted is null || granted.Contains(target);
        }
        if (operation.Equals("Revoke", StringComparison.OrdinalIgnoreCase))
        {
            var removed = isRole ? RemovedTechnicalRoleIds : RemovedTechnicalPermissionIds;
            return ReconcileRemovedTargets || (removed?.Contains(target) ?? false);
        }
        return false;
    }
}

public sealed record PreparedAccountGrant(long AccountId, long RelationshipId, long RecipientId,
    IReadOnlyCollection<long> RoleIds, IReadOnlyCollection<long> PermissionIds);
