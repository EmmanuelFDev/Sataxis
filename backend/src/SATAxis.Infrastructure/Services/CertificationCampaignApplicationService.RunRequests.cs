using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<UseCaseResponse> RequestRetryFailedSourcesAsync(Guid runId, string? operationReason,
        IExecutionQueueService queue, CancellationToken cancellationToken = default)
        => RequestRetryAsync(runId, operationReason, queue, cancellationToken);

    private async Task<UseCaseResponse> RequestRetryAsync(Guid runId, string? operationReason,
        IExecutionQueueService queue, CancellationToken cancellationToken)
    {
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                var mode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
                var reason = OperationReasonRules.NormalizeAndValidate(operationReason, mode);
                var run = await GetRunProgressAsync(runId, ct);
                if (run is null) return UseCaseResponse.NotFound("No se encontró la ejecución de campaña.");
                if (run.Run.CampaignDeleted)
                    return UseCaseResponse.Conflict("La campaña fue eliminada. Su historial se conserva, pero no admite nuevas ejecuciones.");
                if (run.Run.UnavailableEvidenceSourceCount == 0 && run.Run.RetryableDiscoverySourceCount == 0)
                    return UseCaseResponse.BadRequest("La ejecución no tiene capturas ni descubrimientos fallidos pendientes de reintento.");

                var resources = BuildRetryResources(await GetRetryFailedSourcesQueuePlanAsync(runId, ct));
                var item = await queue.EnqueueAsync(new EnqueueExecutionRequest(
                    JobType: CertificationCampaignQueueJobTypes.RetryFailedSources,
                    QueueName: ExecutionQueueNames.Certification,
                    PayloadJson: JsonSerializer.Serialize(new { runId, operationReason = reason }),
                    Priority: "High", PriorityWeight: 25,
                    RequestSource: "CertificationEvidenceRetryConsole",
                    EntityType: nameof(CertificationCampaignRun), MaxAttempts: 3,
                    Resources: resources), ct);
                await _audit.WriteCapturedOperationReasonAsync(
                    "RequestCertificationFailedSourcesRetry",
                    nameof(CertificationCampaignRun), runId,
                    newValues: new { queueItemId = item.PublicId },
                    justification: reason ?? string.Empty,
                    required: mode == OperationReasonMode.Required,
                    cancellationToken: ct);
                return UseCaseResponse.Accepted(new
                {
                    message = "El reintento de las capturas y los descubrimientos fallidos fue enviado al servicio Windows SATAxis Worker.",
                    queueItem = item
                });
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
    }

    private static IReadOnlyList<EnqueueExecutionResourceRequest> BuildRetryResources(CertificationExecutionQueuePlan plan)
    {
        var resources = new List<EnqueueExecutionResourceRequest>
        {
            new($"certification-campaign:{plan.CampaignId:D20}", $"la campaña de certificación {plan.CampaignPublicId:D}")
        };
        resources.AddRange(plan.Connectors.Select(connector => new EnqueueExecutionResourceRequest(
            $"certification-connector:{connector.ConnectorId:D20}",
            $"la captura del Conector {connector.ConnectorCode} - {connector.ConnectorName}")));
        return resources;
    }
}
