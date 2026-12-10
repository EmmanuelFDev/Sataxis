using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IMatrixImportService
{
    Task<MatrixImportSummaryDto> UploadAsync(
        UploadMatrixImportRequest request,
        CancellationToken cancellationToken = default
    );

    Task<MatrixImportBatch?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<MatrixImportSummaryDto?> GetSummaryAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<MatrixImportPreviewDto?> PreviewAsync(
        Guid id,
        int page = 1,
        int pageSize = 50,
        string? sheet = null,
        CancellationToken cancellationToken = default
    );

    Task<MatrixImportPreviewDto?> DetectColumnsAsync(
        Guid id,
        int page = 1,
        int pageSize = 50,
        string? sheet = null,
        CancellationToken cancellationToken = default
    );

    Task<MatrixImportAnalysisDto?> AnalyzeAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<MatrixImportSummaryDto?> MapFieldsAsync(
        Guid id,
        MapMatrixFieldsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<MatrixImportSummaryDto?> ValidateAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<MatrixImportWarning>> GetWarningsAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<MatrixImportWarningPublicResponse>> GetPublicWarningsAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<MatrixImportFile?> GetOriginalFileAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<MatrixImportChange>> GetChangesAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<MatrixImportChangePublicResponse>> GetPublicChangesAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<MatrixImportSummaryDto?> CommitAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );
    Task<MatrixImportSummaryDto?> CommitAsync(Guid id, string? operationReason, CancellationToken cancellationToken)
        => CommitAsync(id, cancellationToken);

    Task<bool> CancelAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );
    Task<bool> CancelAsync(Guid id, string? operationReason, CancellationToken cancellationToken)
        => CancelAsync(id, cancellationToken);

    Task<string> DownloadTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default
    );

}
