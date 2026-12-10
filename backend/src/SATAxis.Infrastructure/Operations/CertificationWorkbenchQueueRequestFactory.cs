using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchQueueRequestFactory
{
    internal static EnqueueExecutionRequest Create(
        CertificationCampaign campaign,
        ScopeResult scope,
        DateTimeOffset availableAt,
        string requestSource,
        bool manualAdditional = false
    )
    {
        var payload = JsonSerializer.Serialize(new
        {
            campaignId = campaign.PublicId,
            campaignPublicId = campaign.PublicId,
            campaignName = campaign.Name,
            scope = scope.Name,
            persons = scope.PersonIds.ToArray(),
            accounts = scope.AccountIds.ToArray(),
            applications = scope.BusinessApplications
                .Select(x => x.GetValueOrDefault("id"))
                .ToArray(),
            connectors = scope.Connectors
                .Select(x => x.GetValueOrDefault("id"))
                .ToArray(),
            evidenceMode = "RequiredAndConsistent",
            manualAdditional,
            notifyRequester = manualAdditional || string.Equals(campaign.Schedule, "RunNow", StringComparison.OrdinalIgnoreCase)
        });

        return new EnqueueExecutionRequest(
            JobType: CertificationCampaignQueueJobTypes.Execute,
            QueueName: ExecutionQueueNames.Certification,
            PayloadJson: payload,
            Priority: "High",
            PriorityWeight: 25,
            AvailableAt: availableAt,
            RequestSource: requestSource,
            EntityType: nameof(CertificationCampaign),
            InternalEntityId: campaign.Id,
            MaxAttempts: 3,
            Resources: BuildExecutionResources(
                campaign,
                scope
            )
        );
    }

    private static IReadOnlyList<EnqueueExecutionResourceRequest> BuildExecutionResources(
        CertificationCampaign campaign,
        ScopeResult scope
    )
    {
        var resources = new List<EnqueueExecutionResourceRequest>
        {
            new(
                $"certification-campaign:{campaign.Id:D20}",
                $"la campaña de certificación {campaign.PublicId:D}"
            )
        };
        resources.AddRange(scope.ConnectorIds.Select(
            (
                connectorId,
                index
            ) =>
            {
                var connector = index < scope.Connectors.Count
                    ? scope.Connectors[index]
                    : new Dictionary<string, object?>();
                var code = Convert.ToString(connector.GetValueOrDefault("code"))
                    ?? connectorId.ToString();
                var name = Convert.ToString(connector.GetValueOrDefault("name"))
                    ?? string.Empty;
                return new EnqueueExecutionResourceRequest(
                    $"certification-connector:{connectorId:D20}",
                    $"la captura del Conector {code} - {name}".TrimEnd(
                        ' ',
                        '-'
                    )
                );
            }
        ));
        return resources
            .GroupBy(
                x => x.ResourceKey,
                StringComparer.Ordinal
            )
            .Select(x => x.First())
            .OrderBy(
                x => x.ResourceKey,
                StringComparer.Ordinal
            )
            .ToArray();
    }
}
