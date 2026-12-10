using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.Services;

internal sealed partial class AccessReconciliationEngine
{
    private SapEvidence? _sapEvidence;

    private sealed record SapEvidence(long ConnectorId,
        IReadOnlyDictionary<(long AccountId, string Kind, long TargetId), Observation> Observations,
        HashSet<long> CompleteAccountIds,
        IReadOnlyDictionary<(long AccountId, string Kind, long TargetId), string> InheritedInformation);

    private async Task<SapEvidence> LoadSapEvidenceAsync(long runId, Connector connector, string snapshot, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(snapshot);
            if (document.RootElement.GetProperty("assignmentScope").GetString() != "Direct")
                throw new InvalidOperationException("La captura SAP no declara el alcance de asignaciones directas.");
            if (document.RootElement.GetProperty("coverage").GetString() is not ("Complete" or "Bounded"))
                throw new InvalidOperationException("La captura SAP no declara una cobertura válida.");
            var completeIds = document.RootElement.GetProperty("completeAccountIds").EnumerateArray()
                .Select(x => x.GetInt64()).ToHashSet();
            var detectedAccounts = await _db.DetectedAccounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ConnectorRunId == runId && x.AccountId.HasValue).ToArrayAsync(ct);
            var accountIds = detectedAccounts.Select(x => x.AccountId!.Value).Distinct().ToArray();
            var links = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters().Include(x => x.Account)
                .Where(x => !x.IsDeleted && x.ConnectorId == connector.Id && accountIds.Contains(x.AccountId)
                    && (x.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified
                        || x.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)).ToArrayAsync(ct);
            var linksByAccount = links.ToLookup(x => x.AccountId);
            var verifiedAccounts = detectedAccounts.Where(x => linksByAccount[x.AccountId!.Value].Any(link =>
                    link.Account is { IsDeleted: false } && link.Account.PersonId == x.PersonId
                    && ObservedAccessRevocationAuthority.IdentityMatches(link, x)))
                .ToDictionary(x => x.AccountId!.Value);
            completeIds.IntersectWith(verifiedAccounts.Keys);
            var accesses = await _db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ConnectorRunId == runId && x.AccountId.HasValue
                    && (x.TechnicalRoleId.HasValue || x.TechnicalPermissionId.HasValue)).ToArrayAsync(ct);
            var observations = new Dictionary<(long, string, long), Observation>();
            var inheritedInformation = new Dictionary<(long, string, long), string>();
            foreach (var access in accesses)
            {
                if (!verifiedAccounts.TryGetValue(access.AccountId!.Value, out var account)
                    || access.PersonId != account.PersonId
                    || access.TechnicalRoleId.HasValue == access.TechnicalPermissionId.HasValue
                    || access.Source != "SapRole" && !SapRoleObservedAccess.IsIndirect(access.Source)) continue;
                var kind = access.TechnicalRoleId.HasValue ? "TechnicalRole" : "TechnicalPermission";
                var key = (access.AccountId.Value, kind, (access.TechnicalRoleId ?? access.TechnicalPermissionId)!.Value);
                if (SapRoleObservedAccess.IsInheritedOnly(access.Source))
                {
                    inheritedInformation.Add(key, SapRoleObservedAccess.Describe(access));
                    continue;
                }
                observations.Add(key,
                    new Observation(true, true, access.Id, SapRoleObservedAccess.Describe(access)));
            }
            return new SapEvidence(connector.Id, observations, completeIds, inheritedInformation);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException)
        {
            throw new InvalidOperationException("La captura SAP no contiene evidencia y cobertura válidas para conciliar.", ex);
        }
    }

    private Observation ObserveSap(long accountId, string kind, long targetId)
    {
        if (_sapEvidence!.Observations.TryGetValue((accountId, kind, targetId), out var observation)) return observation;
        return _sapEvidence.CompleteAccountIds.Contains(accountId)
            ? new Observation(true, false, null, "La lectura SAP completa de esta Cuenta no observó asignación directa vigente. "
                + _sapEvidence.InheritedInformation.GetValueOrDefault((accountId, kind, targetId), ""))
            : new Observation(false, false, null, "La captura SAP no acredita presencia ni ausencia de este acceso para esta Cuenta.");
    }

    private void ApplySapObservations(List<AccountTechnicalRoleAssignment> roles,
        List<AccountTechnicalPermissionAssignment> permissions, Catalog catalog, ConnectorRun? run)
    {
        if (_sapEvidence is null || run is null) return;
        // Estos objetos se leyeron sin seguimiento: son un modelo de comparación, nunca asignaciones
        // persistidas ni nuevas fuentes de acceso esperado o pertenencia directa.
        var roleKeys = roles.Select(x => (x.AccountId, x.TechnicalRoleId)).ToHashSet();
        var permissionKeys = permissions.Select(x => (x.AccountId, x.TechnicalPermissionId)).ToHashSet();
        foreach (var key in _sapEvidence.Observations.Keys)
        {
            if (key.Kind == "TechnicalRole" && roleKeys.Add((key.AccountId, key.TargetId)))
                roles.Add(new AccountTechnicalRoleAssignment { AccountId = key.AccountId, TechnicalRoleId = key.TargetId,
                    DesiredState = TechnicalAccessAssignmentStates.Absent });
            if (key.Kind == "TechnicalPermission" && permissionKeys.Add((key.AccountId, key.TargetId)))
                permissions.Add(new AccountTechnicalPermissionAssignment { AccountId = key.AccountId, TechnicalPermissionId = key.TargetId,
                    DesiredState = TechnicalAccessAssignmentStates.Absent });
        }
        foreach (var role in roles.Where(x => catalog.Roles.GetValueOrDefault(x.TechnicalRoleId)?.ConnectorId == _sapEvidence.ConnectorId))
        {
            var observation = ObserveSap(role.AccountId, "TechnicalRole", role.TechnicalRoleId);
            role.ObservedState = observation.HasEvidence ? observation.IsPresent ? "Present" : "Absent" : "Unknown";
            role.LastObservedAt = observation.HasEvidence ? run.StartedAt : null;
            role.EvidenceReference = observation.Details;
        }
        foreach (var permission in permissions.Where(x => catalog.Permissions.GetValueOrDefault(x.TechnicalPermissionId)?.ConnectorId == _sapEvidence.ConnectorId))
        {
            var observation = ObserveSap(permission.AccountId, "TechnicalPermission", permission.TechnicalPermissionId);
            permission.ObservedState = observation.HasEvidence ? observation.IsPresent ? "Present" : "Absent" : "Unknown";
            permission.LastObservedAt = observation.HasEvidence ? run.StartedAt : null;
            permission.EvidenceReference = observation.Details;
        }
    }
}
