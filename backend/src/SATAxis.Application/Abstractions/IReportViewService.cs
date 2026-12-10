using SATAxis.Application.Operations;

namespace SATAxis.Application.Abstractions;

public interface IReportViewService
{
    Task<ReportViewResult> RequestViewAsync(ReportViewRequest request, CancellationToken cancellationToken = default);
    Task<ReportViewResult?> FindViewAsync(Guid requestId, CancellationToken cancellationToken = default);
    Task CancelViewAsync(Guid requestId, CancellationToken cancellationToken = default);
    Task<ReportPageDto> GenerateViewAsync(Guid requestId, CancellationToken cancellationToken = default);
    Task<bool> HasPendingViewAsync(int reportConcurrency, CancellationToken cancellationToken = default);
    Task RemoveExpiredViewsAsync(CancellationToken cancellationToken = default);
}
