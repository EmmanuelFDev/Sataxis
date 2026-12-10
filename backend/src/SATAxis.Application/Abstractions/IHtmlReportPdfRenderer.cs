namespace SATAxis.Application.Abstractions;

public interface IHtmlReportPdfRenderer
{
    Task<byte[]> RenderAsync(
        string html,
        string ianaTimeZoneId,
        CancellationToken cancellationToken = default);
}
