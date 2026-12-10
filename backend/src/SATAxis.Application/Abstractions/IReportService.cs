using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IReportService
{
    Task<UseCaseResponse> CreateDefinitionAsync(CreateReportDefinitionRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> SaveDefinitionAsync(Guid id, PutReportDefinitionRequest request, CancellationToken cancellationToken = default);
    Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<ReportDefinitionResponse> ToDefinitionResponseAsync(
        ReportDefinition definition,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ReportDefinitionResponse>> ToDefinitionResponsesAsync(
        IReadOnlyCollection<ReportDefinition> definitions,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteDefinitionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteDefinitionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateDefinitionMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task DecorateDefinitionDeletionStateAsync(
        IReadOnlyCollection<ReportDefinition> definitions,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ReportDefinitionResponse>> GetDefinitionsAsync(
        IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken = default
    );
    Task<ReportRunDto> GenerateAsync(
        GenerateReportRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ReportPageDto> QueryAsync(
        ReportQueryRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ReportExportResult> RequestExportAsync(
        ReportExportRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ReportExportResult?> FindExportAsync(
        Guid requestId,
        CancellationToken cancellationToken = default
    );

    Task GenerateExportAsync(
        Guid reportId,
        Guid queueItemId,
        Func<CancellationToken, Task> ensureCanContinue,
        CancellationToken cancellationToken = default
    );

    Task<ReportRun?> GetRunAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<ReportRun?> GetRunMetadataAsync(Guid id, CancellationToken ct = default) => GetRunAsync(id, ct);

    Task<Stream?> OpenRunContentAsync(Guid id, CancellationToken cancellationToken = default);
    Task ValidateCurrentDownloadPermissionAsync(CancellationToken cancellationToken = default);

    async Task<bool> CanContinueDownloadAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await ValidateCurrentDownloadPermissionAsync(cancellationToken);
        return await GetRunMetadataAsync(id, cancellationToken) is { Status: "Completed" };
    }

    Task<SATAxis.Application.Common.PagedResult<ReportRun>> SearchRunsAsync(
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken = default,
        string? format = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        string? entityType = null,
        DateOnly? requestedFrom = null,
        DateOnly? requestedTo = null,
        DateOnly? completedFrom = null,
        DateOnly? completedTo = null
    );

}
