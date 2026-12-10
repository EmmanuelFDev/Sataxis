using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public interface ICertificationCampaignApplicationService
{
    Task<CertificationPersonAccessPage?> GetPersonAccessPageAsync(Guid runId,Guid personId,
        CertificationPersonReadQuery query,string? nodeKey=null,CancellationToken cancellationToken=default);
    Task<CertificationRunFindingPage?> GetPersonFindingsPageAsync(Guid runId,Guid personId,
        CertificationRunFindingQuery query,string? nodeKey=null,CancellationToken cancellationToken=default);
    Task<CertificationPersonIncidentPage?> GetPersonIncidentsPageAsync(Guid runId,Guid personId,
        CertificationPersonIncidentQuery query,string? nodeKey=null,CancellationToken cancellationToken=default);
    Task<UseCaseResponse> RequestRetryFailedSourcesAsync(Guid runId, string? operationReason,
        IExecutionQueueService queue, CancellationToken cancellationToken = default);
    Task<CertificationRemediationBatchPreview?> PreviewRemediationBatchAsync(Guid runId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> RequestRemediateRunAsync(Guid runId, CertificationRemediationBatchRequest request,
        IExecutionQueueService queue, CancellationToken cancellationToken = default);
    Task<CertificationRunPdfData?> GetPdfDataAsync(Guid runId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("No está disponible la preparación del detalle PDF.");

    Task<IReadOnlyList<CertificationOwnerOption>> ListEligibleOwnersAsync(
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CertificationCampaignSummary>> ListOperationalAsync(
        CancellationToken cancellationToken = default
    );
    Task<CertificationCampaignExecutionPage> ListRunsAsync(
        DateTimeOffset? startedFrom = null,
        DateTimeOffset? startedToExclusive = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        string? search = null,
        string? status = null,
        string? verification = null,
        string? hasDeviations = null,
        string? hasIncidents = null
    );
    Task<CertificationCampaignRunSummary?> GetLatestRunForCampaignAsync(
        Guid campaignId,
        DateTimeOffset? startedAfter = null,
        CancellationToken cancellationToken = default
    );
    Task ValidateExecutionAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationExecutionQueuePlan> GetExecutionQueuePlanAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationExecutionQueuePlan> GetRetryFailedSourcesQueuePlanAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationCampaignRunResult> ExecuteAsync(
        Guid campaignId,
        string triggerSource,
        CancellationToken cancellationToken = default,
        Guid? executionQueueItemPublicId = null,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback = null
    );

    Task<CertificationCampaignRunResult> ExecuteRecurringAsync(
        Guid campaignId,
        DateTimeOffset scheduledOccurrenceAt,
        int recurrenceRevision,
        string triggerSource,
        CancellationToken cancellationToken = default,
        Guid? executionQueueItemPublicId = null,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback = null
    );
    Task<CertificationCampaignRunResult> RetryFailedSourcesAsync(
        Guid runId,
        string triggerSource,
        CancellationToken cancellationToken = default,
        Guid? executionQueueItemPublicId = null,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback = null
    );

    Task<CertificationCampaignRunResult?> GetRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<CertificationRunEventView>?> GetRunEventsAsync(
        Guid runId, int page = 1, int pageSize = 100, CancellationToken cancellationToken = default);

    Task<CertificationCampaignRunHeaderResult?> GetRunHeaderAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationRunCoveragePage?> GetRunCoverageAsync(
        Guid runId,
        CertificationRunCoverageQuery query,
        CancellationToken cancellationToken = default
    );

    Task<CertificationRunIncidentPage?> GetRunIncidentsAsync(
        Guid runId,
        CertificationRunIncidentQuery query,
        CancellationToken cancellationToken = default
    );

    Task<CertificationIncidentDeviationPage?> GetRunIncidentDeviationsAsync(
        Guid runId, Guid rootItemId, string incidentId, int page=1, int pageSize=20,
        CancellationToken cancellationToken=default
    );

    Task<CertificationRunIncidentGroupPage?> GetRunIncidentGroupsAsync(Guid runId,int page=1,int pageSize=20,
        CancellationToken cancellationToken=default,string sortBy="",string sortDir="asc");

    Task<CertificationRunFindingPage?> GetRunFindingsAsync(Guid runId,CertificationRunFindingQuery query,
        CancellationToken cancellationToken=default);

    Task<CertificationIncidentAccessPage?> GetRunIncidentAccessesAsync(Guid runId,Guid rootItemId,string incidentId,
        CertificationIncidentAccessQuery query,CancellationToken cancellationToken=default);

    Task<CertificationEvaluation?> GetRunItemAsync(
        Guid runId,
        Guid itemId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationCampaignRunProgressResult?> GetRunProgressAsync(Guid runId,CancellationToken cancellationToken=default);

    Task<CertificationCampaignRunLiveResult?> GetRunLiveAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationUnclassifiedExternalAccessPage?> GetUnclassifiedExternalAccessesAsync(
        Guid runId,
        int page = 1,
        int pageSize = 25,
        Guid? connectorId = null,
        CancellationToken cancellationToken = default,
        Guid? personId = null,
        string? nodeKey = null
    );

    Task<CertificationHierarchyNodePage?> GetHierarchyAsync(
        Guid runId,
        CertificationHierarchyQuery query,
        CancellationToken cancellationToken = default
    );

    Task<CertificationHierarchyPersonSearchPage?> SearchHierarchyPersonRoutesAsync(
        Guid runId,
        string query,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default
    );

    Task<CertificationHierarchyOrphanAccountPage?> GetHierarchyOrphanAccountsAsync(
        Guid runId,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null
    );

    Task<CertificationHierarchyPersonAccessDetail?> GetHierarchyPersonAccessDetailAsync(
        Guid runId,
        string nodeKey,
        Guid personPublicId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CertificationItemAnnotationView>?> GetItemAnnotationsAsync(
        Guid runId,
        Guid itemId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationItemAnnotationView?> AddItemAnnotationAsync(
        Guid runId,
        Guid itemId,
        CertificationItemAnnotationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<CertificationItemAttachmentContent?> GetItemAnnotationAttachmentAsync(
        Guid runId,
        Guid itemId,
        int annotationNumber,
        CancellationToken cancellationToken = default
    );

    Task<CertificationPersonResultPage?> GetPersonResultsAsync(
        Guid runId,
        CertificationPersonResultQuery query,
        CancellationToken cancellationToken = default
    );

    Task<CertificationPersonAccessDetail?> GetPersonAccessDetailAsync(
        Guid runId,
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationPersonReadSummary?> GetPersonReadSummaryAsync(Guid runId,Guid personId,string? nodeKey=null,
        CancellationToken cancellationToken=default);

    Task<CertificationCampaignRunResult?> GetLatestRunAsync(
        CancellationToken cancellationToken = default
    );
    Task<object?> GetCampaignDetailAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationExceptionResult> CreateExceptionsAsync(
        Guid runId,
        CertificationExceptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<CertificationBatchRemediationResult> RemediateRunAsync(
        Guid runId,
        string triggerSource,
        CancellationToken cancellationToken = default,
        IExecutionQueueService? queue = null,
        long? originId = null,
        IReadOnlyList<Guid>? taskIds = null
    );

    Task<UseCaseResponse> DeleteCampaignAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteCampaignByInternalIdAsync(
        long internalCampaignId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateCampaignMutationAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    );

}
