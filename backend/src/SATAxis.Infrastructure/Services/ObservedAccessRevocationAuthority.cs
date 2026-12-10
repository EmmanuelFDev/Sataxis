using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.Services;

internal static class ObservedAccessRevocationAuthority
{
    internal static async Task<bool> IsValidAsync(SataxisDbContext db, AccessRemediationTask task,
        CancellationToken cancellationToken)
    {
        if (!task.CertificationItemId.HasValue && !task.AccessDeviationId.HasValue
            && !task.ApplicationConnectorAccountRecipientId.HasValue)
            return await SynchronizationAccessEvidence.AuthorizesRevocationAsync(db, task, cancellationToken);
        if (task.ApplicationConnectorAccountRecipientId.HasValue || !task.AccountId.HasValue
            || !task.PersonId.HasValue || !task.BusinessApplicationId.HasValue || !task.ConnectorId.HasValue
            || !task.AccountTechnicalConnectionId.HasValue || !task.CertificationItemId.HasValue
            || !task.AccessDeviationId.HasValue
            || task.TechnicalRoleId.HasValue == task.TechnicalPermissionId.HasValue)
            return false;

        var item = await db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.CertificationItemId.Value, cancellationToken);
        var deviation = await db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.AccessDeviationId.Value, cancellationToken);
        if (item is null || deviation is null || deviation.CertificationItemId != item.Id
            || deviation.DeviationType != AccessDeviationTypes.UnauthorizedAccess
            || deviation.Status is AccessDeviationStatuses.Closed or AccessDeviationStatuses.AcceptedRisk
                or AccessDeviationStatuses.FalsePositive or AccessDeviationStatuses.Remediated
            || item.CertificationCampaignId != task.CertificationCampaignId
            || deviation.CertificationCampaignId != task.CertificationCampaignId
            || item.AccessComparisonResult is not (CertificationAccessComparisonResults.Excess or CertificationAccessComparisonResults.Forbidden)
            || !item.IsObservedAccess || (item.AccessComparisonResult == CertificationAccessComparisonResults.Excess && item.IsExpectedAccess)
            || item.AccountId != task.AccountId || item.PersonId != task.PersonId
            || item.BusinessApplicationId != task.BusinessApplicationId
            || item.TechnicalRoleId != task.TechnicalRoleId
            || item.TechnicalPermissionId != task.TechnicalPermissionId
            || deviation.AccountId != task.AccountId || deviation.PersonId != task.PersonId
            || deviation.BusinessApplicationId != task.BusinessApplicationId
            || deviation.TechnicalRoleId != task.TechnicalRoleId
            || deviation.TechnicalPermissionId != task.TechnicalPermissionId)
            return false;

        CertificationObservedSource[] sources;
        try
        {
            sources = JsonSerializer.Deserialize<CertificationObservedSource[]>(item.ObservedAccessSourcesJson) ?? [];
        }
        catch (JsonException)
        {
            return false;
        }
        if (sources.Length == 0 || sources.Any(x => x.SourceType != "PlatformConnector"
            || x.ConnectorId != task.ConnectorId || !x.ConnectorRunId.HasValue
            || !x.RawReference.StartsWith("normalized-access:", StringComparison.Ordinal)
            || !long.TryParse(x.RawReference["normalized-access:".Length..], out _)))
            return false;

        var connector = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.ConnectorId.Value, cancellationToken);
        var relation = await db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.AccountTechnicalConnectionId.Value,
                cancellationToken);
        if (connector is null || relation is null || relation.AccountId != task.AccountId
            || relation.ConnectorId != connector.Id
            || relation.TechnicalConnectionId != connector.TechnicalConnectionId
            || relation.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified
                or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            || string.IsNullOrWhiteSpace(relation.ExternalAccountId))
            return false;

        var resource = await FindResourceAsync(db, task, connector.TechnicalConnectionId, cancellationToken);
        if (resource is null || !await HasExclusivePhysicalTargetAsync(db, resource, task.TechnicalRoleId,
                task.TechnicalPermissionId, cancellationToken))
            return false;

        foreach (var source in sources)
        {
            var accessId = long.Parse(source.RawReference["normalized-access:".Length..]);
            var observed = await db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == accessId && x.ConnectorRunId == source.ConnectorRunId
                    && x.AccountId == task.AccountId && x.PersonId == task.PersonId
                    && x.BusinessApplicationId == task.BusinessApplicationId
                    && x.TechnicalRoleId == task.TechnicalRoleId
                    && x.TechnicalPermissionId == task.TechnicalPermissionId, cancellationToken);
            var detectedAccount = await db.DetectedAccounts.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.ConnectorRunId == source.ConnectorRunId
                    && x.AccountId == task.AccountId && x.PersonId == task.PersonId, cancellationToken);
            var runMatches = await db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => x.Id == source.ConnectorRunId && x.ConnectorId == task.ConnectorId,
                    cancellationToken);
            if (observed is null || detectedAccount is null || !runMatches
                || observed.Source is "SQLRoleInherited" or "SQLPermissionInherited"
                || SapRoleObservedAccess.IsInheritedOnly(observed.Source)
                || !string.Equals(source.ExternalReference,
                    string.IsNullOrWhiteSpace(observed.ExternalTechnicalAccessId)
                        ? observed.TechnicalAccessCode : observed.ExternalTechnicalAccessId,
                    StringComparison.OrdinalIgnoreCase)
                || !IdentityMatches(relation, detectedAccount)
                || !MatchesCapturedResource(resource, observed, source.ExternalReference))
                return false;
        }
        return true;
    }

    private static async Task<TechnicalAccessResource?> FindResourceAsync(SataxisDbContext db,
        AccessRemediationTask task, long technicalConnectionId,
        CancellationToken cancellationToken)
    {
        var targetResourceId = task.TechnicalPermissionId.HasValue
            ? await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == task.TechnicalPermissionId.Value
                    && x.BusinessApplicationId == task.BusinessApplicationId && x.ConnectorId == task.ConnectorId)
                .Select(x => (long?)x.TechnicalAccessResourceId)
                .SingleOrDefaultAsync(cancellationToken)
            : await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == task.TechnicalRoleId!.Value
                    && x.BusinessApplicationId == task.BusinessApplicationId && x.ConnectorId == task.ConnectorId
                    && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
                .Select(x => x.TechnicalAccessResourceId)
                .SingleOrDefaultAsync(cancellationToken);
        return await db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == targetResourceId
                && x.TechnicalConnectionId == technicalConnectionId, cancellationToken);
    }

    internal static async Task<bool> HasExclusivePhysicalTargetAsync(SataxisDbContext db,
        TechnicalAccessResource target, long? roleId, long? permissionId, CancellationToken cancellationToken)
    {
        var connectorIds = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == target.TechnicalConnectionId)
            .Select(x => x.Id).ToArrayAsync(cancellationToken);
        var permissionResources = await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && connectorIds.Contains(x.ConnectorId)
                && x.Id != permissionId)
            .Select(x => x.TechnicalAccessResourceId).ToArrayAsync(cancellationToken);
        var roleResources = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId.HasValue && connectorIds.Contains(x.ConnectorId.Value)
                && x.Id != roleId
                && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && x.TechnicalAccessResourceId.HasValue)
            .Select(x => x.TechnicalAccessResourceId!.Value).ToArrayAsync(cancellationToken);
        var otherResourceIds = permissionResources.Concat(roleResources).Distinct().ToArray();
        if (otherResourceIds.Contains(target.Id)) return false;

        var resources = await db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == target.TechnicalConnectionId
                && otherResourceIds.Contains(x.Id))
            .ToArrayAsync(cancellationToken);
        var references = PhysicalReferences(target);
        return references.Length > 0 && !resources.Any(other => SharesPhysicalReference(target, references, other));
    }

    private static bool SharesPhysicalReference(TechnicalAccessResource target, string[] references, TechnicalAccessResource other)
    {
        if (UsesScopedSqlIdentity(target) && target.ExternalReferenceType == other.ExternalReferenceType)
        {
            // El ámbito de tabla incluye el identificador externo de Aplicación (SisID en SoftwareSecurity).
            var reference = SqlCustomAccessIdentity.NormalizeReference(target.ExternalReference);
            return (reference.Length > 0 && SqlCustomAccessIdentity.MatchesReference(other, reference,
                    target.ExternalReferenceType, target.ExternalScope))
                || (!string.IsNullOrWhiteSpace(target.ResolvedExternalReference)
                    && string.Equals(target.ResolvedExternalReference, other.ResolvedExternalReference, StringComparison.OrdinalIgnoreCase));
        }
        return PhysicalReferences(other).Intersect(references, StringComparer.OrdinalIgnoreCase).Any();
    }

    private static bool MatchesCapturedResource(TechnicalAccessResource resource, DetectedTechnicalAccess observed, string reference)
    {
        if (!UsesScopedSqlIdentity(resource)) return MatchesPhysicalReference(resource, reference);

        // El ID visible del hallazgo puede ser el código de catálogo. La captura conserva el destino SQL consultado.
        try
        {
            using var raw = JsonDocument.Parse(observed.RawJson);
            return raw.RootElement.ValueKind == JsonValueKind.Object
                && raw.RootElement.TryGetProperty("evidence", out var evidence)
                && evidence.ValueKind == JsonValueKind.String
                && JsonSerializer.Deserialize<ExternalSqlAccessObservation>(evidence.GetString()!) is { } sqlObservation
                && !string.IsNullOrWhiteSpace(sqlObservation.AccessCode)
                && SqlCustomAccessIdentity.MatchesReference(resource, sqlObservation.AccessCode,
                    sqlObservation.ExternalReferenceType, sqlObservation.ExternalScope);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool UsesScopedSqlIdentity(TechnicalAccessResource resource)
        => resource.ExternalReferenceType is "SqlEntitlementTable" or "SqlCustomCommand";

    internal static bool MatchesPhysicalReference(TechnicalAccessResource resource, string reference)
        => UsesScopedSqlIdentity(resource)
            ? !string.IsNullOrWhiteSpace(resource.ResolvedExternalReference)
                && string.Equals(resource.ResolvedExternalReference.Trim(), reference, StringComparison.OrdinalIgnoreCase)
            : PhysicalReferences(resource).Contains(reference, StringComparer.OrdinalIgnoreCase);

    private static string[] PhysicalReferences(TechnicalAccessResource resource)
        => new[] { resource.ExternalReference, resource.ResolvedExternalReference, resource.ResolvedResourcePath }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static bool IdentityMatches(AccountTechnicalConnection relation, DetectedAccount detectedAccount)
    {
        if (string.Equals(relation.ExternalAccountId, detectedAccount.ExternalId, StringComparison.OrdinalIgnoreCase))
            return true;
        try
        {
            using var document = JsonDocument.Parse(detectedAccount.RawJson);
            return document.RootElement.TryGetProperty("SecurityIdentifier", out var sid)
                && string.Equals(relation.ExternalAccountId, sid.GetString(), StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
