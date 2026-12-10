using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Worker.QueueProcessing;

public sealed class ReportGenerationQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly IReportService _reports;
    private readonly ICertificationRunPdfExportService? _pdf;
    private readonly IReportViewService? _views;

    public ReportGenerationQueueJobHandler(
        IReportService reports,
        ICertificationRunPdfExportService? pdf = null,
        IReportViewService? views = null
    )
    {
        _reports = reports;
        _pdf = pdf;
        _views = views ?? reports as IReportViewService;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, ExecutionQueueTypes.ReportGeneration, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        await context.UpdateProgressAsync(35, null, null, "Generando reporte operativo", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        if (context.Item.RequestSource == ReportViewContracts.RequestSource
            || context.Payload.GetString("purpose", "") == ReportViewContracts.RequestSource)
        {
            if (_views is null) throw new InvalidOperationException("El Worker no dispone del generador de vistas.");
            await context.UpdateProgressAsync(45, null, null, "Consultando página del reporte", cancellationToken);
            var page = await context.RunWithCancellationControlAsync(
                ct => _views.GenerateViewAsync(context.Item.PublicId, ct), cancellationToken);
            await context.EnsureCanContinueAsync(cancellationToken);
            return new { page };
        }

        var reportCode = context.Payload.GetString("reportCode", "CERTIFICATION_EXECUTIVE_SUMMARY");
        if (reportCode == CertificationRunPdfDocument.ReportCode)
        {
            if (_pdf is null || !Guid.TryParse(context.Payload.GetString("reportId", ""), out var reportId))
                throw new InvalidOperationException("La solicitud PDF no contiene una exportación válida.");
            await context.UpdateProgressAsync(45, null, null, "Preparando páginas del PDF de certificación", cancellationToken);
            async Task CheckControl(CancellationToken ct)
            {
                try { await context.EnsureCanContinueAsync(ct); }
                catch (ExecutionQueueControlRequestedException exception)
                { throw new CertificationPdfControlException(exception.Message, exception.Cancelled); }
            }
            try
            {
                await context.RunWithCancellationControlAsync(async ct =>
                {
                    await _pdf.GenerateAsync(reportId, context.Item.PublicId, CheckControl, ct);
                    return reportId;
                }, cancellationToken);
            }
            catch (CertificationPdfControlException exception)
            { throw new ExecutionQueueControlRequestedException(exception.Message, exception.Cancelled); }
            return new { reportId, status = "Completed" };
        }
        if (Guid.TryParse(context.Payload.GetString("reportId", ""), out var genericReportId))
        {
            await context.UpdateProgressAsync(45, null, null, "Preparando datos del reporte", cancellationToken);
            async Task CheckExportControl(CancellationToken ct)
            {
                try { await context.EnsureCanContinueAsync(ct); }
                catch (ExecutionQueueControlRequestedException exception)
                { throw new ReportExportControlException(exception.Message, exception.Cancelled); }
            }
            try
            {
                await context.RunWithCancellationControlAsync(async ct =>
                {
                    await _reports.GenerateExportAsync(genericReportId, context.Item.PublicId, CheckExportControl, ct);
                    return genericReportId;
                }, cancellationToken);
            }
            catch (ReportExportControlException exception)
            { throw new ExecutionQueueControlRequestedException(exception.Message, exception.Cancelled); }
            return new { reportId = genericReportId, status = "Completed" };
        }
        var format = context.Payload.GetString("format", "PDF");
        var filtersJson = context.Payload.GetString("filtersJson", "{}");
        var result = await _reports.GenerateAsync(new GenerateReportRequest(reportCode, format, null, null, filtersJson), cancellationToken);

        return result;
    }
}
