using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IReportWorkbookPreviewService
{
    Task<ReportWorkbookPreviewDto> ReadAsync(
        ReportRun run,
        int sheetIndex,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
}
