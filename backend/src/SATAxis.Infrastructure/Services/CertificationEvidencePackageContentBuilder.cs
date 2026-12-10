using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationEvidencePackageContentBuilder
{
    internal static IReadOnlyList<CertificationEvidencePackageItem> BuildItems(
        long packageId,
        CertificationCampaign campaign,
        CertificationCampaignRun run,
        CertificationEvidencePreparationResult evidence,
        IReadOnlyList<CertificationItem> items
    )
    {
        var packageItems = new List<CertificationEvidencePackageItem>(items.Count + 2);

        AddItem(
            packageItems,
            packageId,
            "CampaignScope",
            campaign.Id,
            "Alcance de campaña",
            JsonSerializer.Serialize(new
            {
                campaign = campaign.PublicId,
                campaign.Code,
                campaign.Name,
                run = run.PublicId,
                run.RunNumber,
                run.EvaluationVersion,
                scope = Deserialize<object>(run.ScopeSnapshotJson)
            }));
        AddItem(
            packageItems,
            packageId,
            "ConnectorEvidence",
            run.Id,
            "Fotografía de plataformas",
            JsonSerializer.Serialize(evidence));

        foreach (var item in items)
        {
            AddItem(
                packageItems,
                packageId,
                "CertificationItem",
                item.Id,
                $"Ítem {item.SequenceNumber}: {CertificationAccessLabel.Format(item.AccessDisplayName, item.AccessKind == CertificationAccessKinds.PlatformAccount ? null : item.AccessCode)}",
                JsonSerializer.Serialize(new
                {
                    item = item.PublicId,
                    item.SequenceNumber,
                    item.PersonId,
                    item.AccountId,
                    item.TechnicalPlatformId,
                    item.BusinessApplicationId,
                    item.AccessKind,
                    item.AccessCode,
                    item.AccessDisplayName,
                    item.AccessComparisonResult,
                    item.IsExpectedAccess,
                    item.IsObservedAccess,
                    expectedSources = Deserialize<object>(item.ExpectedAccessSourcesJson),
                    observedSources = Deserialize<object>(item.ObservedAccessSourcesJson),
                    fulfillmentTarget = Deserialize<object>(item.FulfillmentTargetSnapshotJson),
                    effectiveCapabilities = Deserialize<object>(item.EffectiveCapabilitiesSnapshotJson),
                    technicalRoleResolutions = Deserialize<object>(item.TechnicalRoleResolutionSnapshotJson),
                    evidence = Deserialize<object>(item.AccessEvaluationEvidenceJson),
                    item.EvaluationExplanation,
                    item.EvaluatedAt,
                    item.EvaluationVersion
                }));
        }

        return packageItems;
    }

    internal static string ComputeIntegrityHash(
        IReadOnlyList<CertificationEvidencePackageItem> items
    )
    {
        return Sha256Hasher.ComputeLowerHex(
            string.Join(
                "\n",
                items.Select(item =>
                    $"{item.EvidenceType}|{item.SourceEntityId}|{item.ContentHash}")));
    }

    internal static void AddItem(
        ICollection<CertificationEvidencePackageItem> target,
        long packageId,
        string type,
        long? entityId,
        string name,
        string content
    )
    {
        target.Add(
            new CertificationEvidencePackageItem
            {
                CertificationEvidencePackageId = packageId,
                EvidenceType = type,
                SourceEntityId = entityId,
                Name = name,
                EvidenceJson = content,
                ContentHash = Sha256Hasher.ComputeLowerHex(content)
            });
    }

    private static T? Deserialize<T>(
        string json
    )
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch
        {
            return default;
        }
    }
}
