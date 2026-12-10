using Microsoft.Playwright;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.Reports;

public sealed class ChromiumHtmlReportPdfRenderer(IHostEnvironment environment, IConfiguration configuration)
    : IHtmlReportPdfRenderer, IDisposable
{
    private readonly SemaphoreSlim _slot = new(1, 1);

    public async Task<byte[]> RenderAsync(
        string html,
        string ianaTimeZoneId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(html))
            throw new ArgumentException("El reporte no contiene una presentación imprimible.", nameof(html));
        using var capacity = await ChromiumPdfOutput.AcquireAsync(cancellationToken);
        await _slot.WaitAsync(cancellationToken);
        try
        {
            var browsers = configuration["CertificationPdf:BrowsersDirectory"]
                ?? Path.Combine(environment.ContentRootPath, "PdfBrowsers");
            Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", browsers);
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new()
            {
                Headless = true,
                Timeout = 30000
            });
            using var cancelled = cancellationToken.Register(() => _ = browser.CloseAsync());
            await using var context = await browser.NewContextAsync(new()
            {
                Locale = "es-AR",
                TimezoneId = ianaTimeZoneId
            });
            var page = await context.NewPageAsync();
            await page.SetContentAsync(html, new()
            {
                WaitUntil = WaitUntilState.NetworkIdle,
                Timeout = 60000
            });
            cancellationToken.ThrowIfCancellationRequested();
            var pdf = await ChromiumPdfOutput.PrintAsync(page, ChromiumPdfOutput.Options(14, 15, 10, 10,
                "<div style='font-family:Arial;font-size:8px;width:100%;margin:0 10mm;color:#64748b'>SATAxis · Reporte</div>",
                "<div style='font-family:Arial;font-size:8px;width:100%;margin:0 10mm;color:#64748b'>Página <span class='pageNumber'></span> de <span class='totalPages'></span></div>"), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return pdf;
        }
        catch (PlaywrightException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (PlaywrightException exception)
        {
            throw new InvalidOperationException("No se pudo imprimir el reporte. Revise el navegador PDF empaquetado con el Worker.", exception);
        }
        finally
        {
            _slot.Release();
        }
    }

    public void Dispose() => _slot.Dispose();
}
