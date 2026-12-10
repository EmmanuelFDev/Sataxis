using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Persistence;

internal sealed class AccessDeviationIdentityResolver
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly Dictionary<long, CertificationItem> _items;
    private readonly Dictionary<long, long?> _companies;
    private readonly Dictionary<long, long?> _campaignCompanies;
    private readonly Dictionary<long, CertificationCampaignRun> _runs;
    private readonly Dictionary<long, long> _roleConnectors;
    private readonly Dictionary<long, long> _permissionConnectors;
    private readonly Dictionary<long, long> _applicationConnectors;
    private readonly Dictionary<long, Guid> _connectorPublicIds;
    private readonly Dictionary<long, string> _roleFingerprints;
    private readonly Dictionary<long, string> _permissionFingerprints;

    private AccessDeviationIdentityResolver(Dictionary<long, CertificationItem> items,
        Dictionary<long, long?> companies, Dictionary<long, long?> campaignCompanies,
        Dictionary<long, CertificationCampaignRun> runs, Dictionary<long, long> roleConnectors,
        Dictionary<long, long> permissionConnectors, Dictionary<long, long> applicationConnectors, Dictionary<long, Guid> connectorPublicIds,
        Dictionary<long, string> roleFingerprints, Dictionary<long, string> permissionFingerprints)
    {
        _items = items; _companies = companies; _campaignCompanies = campaignCompanies;
        _runs = runs; _roleConnectors = roleConnectors; _permissionConnectors = permissionConnectors;
        _applicationConnectors = applicationConnectors;
        _connectorPublicIds = connectorPublicIds;
        _roleFingerprints = roleFingerprints; _permissionFingerprints = permissionFingerprints;
    }

    internal static async Task<AccessDeviationIdentityResolver> LoadAsync(SataxisDbContext db,
        IReadOnlyCollection<AccessDeviation> deviations, IReadOnlyCollection<CertificationItem> newItems,
        CancellationToken ct)
    {
        var itemIds = deviations.Where(x => x.CertificationItemId.HasValue).Select(x => x.CertificationItemId!.Value).Distinct().ToArray();
        var items = await db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var allItems = items.Values.Concat(newItems).ToArray();
        var personIds = deviations.Select(x => x.PersonId).Concat(allItems.Select(x => x.PersonId)).OfType<long>().Distinct().ToArray();
        var campaignIds = deviations.Select(x => x.CertificationCampaignId).Concat(allItems.Select(x => (long?)x.CertificationCampaignId)).OfType<long>().Distinct().ToArray();
        var runIds = allItems.Select(x => x.CertificationCampaignRunId).Distinct().ToArray();
        var roleIds = deviations.Select(x => x.TechnicalRoleId).Concat(allItems.Select(x => x.TechnicalRoleId)).OfType<long>().Distinct().ToArray();
        var permissionIds = deviations.Select(x => x.TechnicalPermissionId).Concat(allItems.Select(x => x.TechnicalPermissionId)).OfType<long>().Distinct().ToArray();
        var appConnectorIds = deviations.Select(x => x.BusinessApplicationConnectorId).OfType<long>().Distinct().ToArray();
        var explicitConnectorIds = deviations.Select(x => x.ConnectorId).OfType<long>()
            .Concat(allItems.SelectMany(x => (Deserialize<CertificationObservedSource[]>(x.ObservedAccessSourcesJson) ?? [])
                .Select(source => source.ConnectorId).OfType<long>()))
            .Concat(allItems.Select(x => Deserialize<CertificationFulfillmentTargetSnapshot>(x.FulfillmentTargetSnapshotJson)?.QueryOperation?.ConnectorId).OfType<long>())
            .Distinct().ToArray();
        var roles = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id)).ToArrayAsync(ct);
        var permissions = await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id)).ToArrayAsync(ct);
        var applicationConnectors = await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => appConnectorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.ConnectorId, ct);
        var connectorIds = explicitConnectorIds.Concat(roles.Select(x => x.ConnectorId).OfType<long>()).Concat(permissions.Select(x => x.ConnectorId))
            .Concat(applicationConnectors.Values).Distinct().ToArray();
        var connectors = await db.Connectors.AsNoTracking().IgnoreQueryFilters().Include(x => x.TechnicalConnection)
            .Where(x => connectorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return new(items,
            await db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.CompanyId, ct),
            await db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters().Where(x => campaignIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => (long?)x.CompanyId, ct),
            await db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters().Where(x => runIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct),
            roles.Where(x => x.ConnectorId.HasValue).ToDictionary(x => x.Id, x => x.ConnectorId!.Value), permissions.ToDictionary(x => x.Id, x => x.ConnectorId),
            applicationConnectors, connectors.ToDictionary(x => x.Key, x => x.Value.PublicId),
            roles.ToDictionary(x => x.Id, x => x.TechnicalAccessResourceId.HasValue
                && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && x.ConnectorId.HasValue
                    ? AccessImpactService.AccessDefinitionFingerprint(connectors.GetValueOrDefault(x.ConnectorId.Value), null, x) : ""),
            permissions.ToDictionary(x => x.Id, x => x.TechnicalAccessResourceId > 0
                ? AccessImpactService.AccessDefinitionFingerprint(connectors.GetValueOrDefault(x.ConnectorId), x, null) : ""));
    }

    internal AccessDeviationIdentity Resolve(AccessDeviation deviation, bool ignoreCertification = false)
    {
        var item = deviation.CertificationItemId.HasValue ? _items.GetValueOrDefault(deviation.CertificationItemId.Value) : null;
        if (item is not null && !ignoreCertification) return Resolve(item);
        var connector = deviation.ConnectorId
            ?? Connector(_applicationConnectors, deviation.BusinessApplicationConnectorId)
            ?? Connector(_roleConnectors, deviation.TechnicalRoleId)
            ?? Connector(_permissionConnectors, deviation.TechnicalPermissionId);
        var company = Company(deviation.PersonId, deviation.CertificationCampaignId);
        var recipientCondition = deviation.PersonId.HasValue
            && deviation.DeviationType is AccessDeviationTypes.MissingRecipientAccount or AccessDeviationTypes.AmbiguousRecipientAccount;
        var accountCondition = deviation.DeviationType is AccessDeviationTypes.OrphanAccount
            or AccessDeviationTypes.MissingRecipientAccount or AccessDeviationTypes.AmbiguousRecipientAccount;
        var kind = accountCondition ? "PlatformAccount" : deviation.DeviationType == AccessDeviationTypes.SoDViolation ? "Other"
            : deviation.TechnicalRoleId.HasValue ? "TechnicalRole" : deviation.TechnicalPermissionId.HasValue ? "TechnicalPermission" : "Other";
        var comparison = deviation.DeviationType switch
        {
            AccessDeviationTypes.MissingRequiredAccess => "Missing",
            AccessDeviationTypes.UnauthorizedAccess => "Excess",
            AccessDeviationTypes.OrphanAccount => "Orphan",
            _ => deviation.DeviationType
        };
        // Los controles sin objetivo físico conservan su identidad operativa propia.
        var specific = kind == "Other" || recipientCondition || accountCondition && !deviation.AccountId.HasValue ? deviation.DeviationNumber
            : kind == "TechnicalRole" ? _roleFingerprints.GetValueOrDefault(deviation.TechnicalRoleId!.Value, "")
            : kind == "TechnicalPermission" ? _permissionFingerprints.GetValueOrDefault(deviation.TechnicalPermissionId!.Value, "") : "";
        var physical = kind is "TechnicalRole" or "TechnicalPermission" && specific.Length > 0;
        // Resolver el receptor agrega la Cuenta, pero no cambia el expediente de la necesidad lógica.
        // La identidad física de una Cuenta huérfana conserva su contrato independiente.
        var target = Target(company, accountCondition && !recipientCondition && deviation.AccountId.HasValue ? null : deviation.PersonId,
            recipientCondition ? null : deviation.AccountId, deviation.BusinessApplicationId,
            connector, physical ? "PhysicalAccess" : kind, physical ? null : deviation.TechnicalRoleId ?? deviation.TechnicalPermissionId, specific);
        var date = deviation.SourceDetectedAt ?? deviation.UpdatedAt ?? (deviation.CreatedAt == default ? DateTimeOffset.UtcNow : deviation.CreatedAt);
        return new(Hash(target + "|" + comparison), target, company, connector,
            accountCondition ? "Account" : kind == "Other" ? "Other" : "Access", comparison, deviation.SourceEvidenceAt ?? date, date, null);
    }

    internal AccessDeviationIdentity Resolve(CertificationItem item)
    {
        var run = _runs.GetValueOrDefault(item.CertificationCampaignRunId);
        var fulfillment = Deserialize<CertificationFulfillmentTargetSnapshot>(item.FulfillmentTargetSnapshotJson);
        var observed = Deserialize<CertificationObservedSource[]>(item.ObservedAccessSourcesJson) ?? [];
        var connectorIds = observed.Select(x => x.ConnectorId).OfType<long>().Distinct().ToArray();
        var connector = fulfillment?.QueryOperation?.ConnectorId
            ?? (connectorIds.Length == 1 ? connectorIds[0] : (long?)null)
            ?? Connector(_roleConnectors, item.TechnicalRoleId)
            ?? Connector(_permissionConnectors, item.TechnicalPermissionId);
        var company = run?.CompanyIdSnapshot ?? Company(item.PersonId, item.CertificationCampaignId);
        var dated = observed.Select(x => x.ObservedAt).OfType<DateTimeOffset>().ToArray();
        var start = run?.StartedAt ?? item.EvaluatedAt ?? DateTimeOffset.UtcNow;
        var source = connector.HasValue && _connectorPublicIds.TryGetValue(connector.Value, out var publicId)
            ? (Deserialize<CertificationEvidenceSourceResult[]>(run?.EvidenceSourcesJson ?? "[]") ?? [])
                .FirstOrDefault(x => x.ConnectorId == publicId && CertificationEvidenceSourceEvaluator.IsAvailable(x)) : null;
        var absenceProven = item.AccountId.HasValue && source is not null
            && CertificationEvidenceSourceEvaluator.ProvesAbsence(source, item.AccountId.Value);
        var evidence = dated.Length > 0 ? dated.Min() : absenceProven && source!.CapturedAt.HasValue
            ? source.CapturedAt.Value : DateTimeOffset.MinValue;
        if (evidence > start) evidence = start;
        var category = item.AccessKind is "TechnicalRole" or "TechnicalPermission" ? "Access"
            : item.AccessKind == "PlatformAccount" ? "Account" : "Other";
        var canonical = category == "Other" ? item.CanonicalAccessKey : category == "Access"
            ? fulfillment?.QueryOperation?.AccessDefinitionFingerprint is { Length: > 0 } frozen ? frozen
                : item.TechnicalRoleId.HasValue ? _roleFingerprints.GetValueOrDefault(item.TechnicalRoleId.Value, "")
                : item.TechnicalPermissionId.HasValue ? _permissionFingerprints.GetValueOrDefault(item.TechnicalPermissionId.Value, "") : "" : "";
        if (category == "Account" && !item.AccountId.HasValue)
            canonical = observed.Length == 1 && !string.IsNullOrWhiteSpace(observed[0].ExternalReference)
                ? observed[0].ExternalReference : "unresolved:" + item.PublicId.ToString("N");
        // Sin Cuenta/Conector exactos no se reúnen ítems por campos nulos.
        if ((!item.AccountId.HasValue && !item.PersonId.HasValue) || !connector.HasValue || connector <= 0)
            canonical += "|unresolved:" + item.PublicId.ToString("N");
        var target = Target(company, category == "Account" && item.AccountId.HasValue ? null : item.PersonId, item.AccountId, item.BusinessApplicationId, connector,
            category == "Access" && canonical.Length > 0 ? "PhysicalAccess" : item.AccessKind,
            category == "Access" && canonical.Length > 0 ? null : item.TechnicalRoleId ?? item.TechnicalPermissionId, canonical);
        return new(Hash(target + "|" + item.AccessComparisonResult), target, company, connector, category,
            item.AccessComparisonResult, evidence, item.EvaluatedAt ?? start, item.CertificationCampaignRunId);
    }

    internal static bool CanClose(CertificationItem item)
        => (item.AccessComparisonResult is "Compliant" or "NotApplicable"
            || item.AccessKind is "TechnicalRole" or "TechnicalPermission"
                && item.AccessComparisonResult is "Missing" or "Excess" or "Forbidden")
           && Deserialize<EvaluationEvidence>(item.AccessEvaluationEvidenceJson)?.EvidenceAvailable == true;

    internal static bool ResolvesCondition(string previous, string comparison)
        => comparison is "Compliant" or "NotApplicable"
            || previous == "Missing" && (comparison is "Excess" or "Forbidden")
            || (previous is "Excess" or "Forbidden") && comparison == "Missing";

    internal Guid? PublicRunId(long? runId) => runId.HasValue ? _runs.GetValueOrDefault(runId.Value)?.PublicId : null;

    private long? Company(long? personId, long? campaignId)
        => (personId.HasValue ? _companies.GetValueOrDefault(personId.Value) : null)
            ?? (campaignId.HasValue ? _campaignCompanies.GetValueOrDefault(campaignId.Value) : null);

    private static long? Connector(Dictionary<long, long> values, long? id)
        => id.HasValue && values.TryGetValue(id.Value, out var connector) && connector > 0 ? connector : null;

    private static string Target(long? company, long? person, long? account, long? application,
        long? connector, string kind, long? target, string specific)
        => Hash($"{company}|{person}|{account}|{application}|{connector}|{kind}|{target}|{specific}");

    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static T? Deserialize<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json, JsonOptions); }
        catch (JsonException) { return default; }
    }
    private sealed record EvaluationEvidence(bool EvidenceAvailable);
}
