using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

/// <summary>
/// Casos de uso del workbench de certificación. Presentación solamente publica
/// contratos HTTP y delega toda consulta, orquestación y regla de negocio.
/// </summary>
public interface ICertificationWorkbenchApplicationService
{
    Task<UseCaseResponse> PauseRunAsync(Guid runId, CertificationRunControlRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ResumeRunAsync(Guid runId, CertificationRunControlRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> CancelRunAsync(Guid runId, CertificationRunControlRequest request, CancellationToken cancellationToken = default);
    Task ApplyScheduleByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ExecuteManuallyAsync(Guid campaignId, string? operationReason = null, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> RunDraftAsync(Guid campaignId, byte[] rowVersion, string? operationReason, CancellationToken cancellationToken);
    Task<UseCaseResponse> GetSummaryAsync(
        CancellationToken cancellationToken = default
    );
    Task<UseCaseResponse> GetCatalogAsync(
        CancellationToken cancellationToken = default
    );
    Task<UseCaseResponse> PreviewAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> SaveDraftAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetDraftForEditAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetCampaignForCloneAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateDraftAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PatchDraftAsync(Guid id, JsonElement payload, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> CloneAsDraftAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ScheduleDraftAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ReprogramScheduledAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CancelScheduledAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PauseRecurrenceAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ResumeRecurrenceAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CancelRecurrenceAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> VerifyRunAsync(
        Guid runId,
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> RunAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ScheduleAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetCampaignTableAsync(CertificationCampaignTableQuery query,CancellationToken cancellationToken);

    Task<UseCaseResponse> GetCampaignsAsync(
        CancellationToken cancellationToken = default
    );
    Task<UseCaseResponse> GetCampaignDetailAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetAccessDeviationsAsync(
        CancellationToken cancellationToken = default
    );
}
