using System.Net;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Playwright;
using SATAxis.Application.Certification;

namespace SATAxis.Worker.Reports;

public sealed class ChromiumCertificationPdfRenderer(IHostEnvironment environment, IConfiguration configuration) : ICertificationPdfRenderer, IDisposable
{
    private readonly SemaphoreSlim _slot = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<byte[]> RenderAsync(CertificationRunPdfDocument document, CancellationToken ct)
    {
        using var capacity = await ChromiumPdfOutput.AcquireAsync(ct);
        await _slot.WaitAsync(ct);
        try
        {
            var root = Path.GetFullPath(configuration["CertificationPdf:TemplateDirectory"]
                ?? Path.Combine(environment.ContentRootPath, "CertificationPdfTemplate"));
            if (!File.Exists(Path.Combine(root, "certification-pdf.html")))
                throw new InvalidOperationException("No se encontró la plantilla de impresión de certificaciones en el Worker.");
            var browsers = configuration["CertificationPdf:BrowsersDirectory"] ?? Path.Combine(environment.ContentRootPath, "PdfBrowsers");
            Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", browsers);
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Timeout = 30000 });
            using var cancelled = ct.Register(() => _ = browser.CloseAsync());
            await using var context = await browser.NewContextAsync(new() { Locale = "es-AR", TimezoneId = document.IanaTimeZone });
            await context.RouteAsync("**/*", async route =>
            {
                var uri = new Uri(route.Request.Url);
                var path = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/')));
                var type = Path.GetExtension(path).ToLowerInvariant() switch
                {
                    ".html" => "text/html", ".js" => "text/javascript", ".css" => "text/css",
                    ".woff2" => "font/woff2", ".woff" => "font/woff", ".svg" => "image/svg+xml", ".png" => "image/png", _ => null
                };
                if (uri.Host != "sataxis.pdf.local" || route.Request.Method != "GET" || type is null
                    || !path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                {
                    await route.AbortAsync();
                    return;
                }
                await route.FulfillAsync(new() { ContentType = type, BodyBytes = await File.ReadAllBytesAsync(path, ct) });
            });
            await context.AddInitScriptAsync("window.certificationPdfDocument = " + JsonSerializer.Serialize(document, JsonOptions) + ";");
            var page = await context.NewPageAsync();
            var errors = new ConcurrentQueue<string>();
            page.PageError += (_, error) => errors.Enqueue(error);
            page.RequestFailed += (_, request) =>
            {
                if (Path.GetExtension(new Uri(request.Url).AbsolutePath) is ".js" or ".css" or ".woff2" or ".woff")
                    errors.Enqueue("No se pudo cargar un recurso de la plantilla PDF.");
            };
            await page.GotoAsync("https://sataxis.pdf.local/certification-pdf.html", new() { WaitUntil = WaitUntilState.Load, Timeout = 60000 });
            await page.WaitForFunctionAsync("window.certificationPdfReady === true", null, new() { Timeout = 120000 });
            if (errors.Count > 0) throw new InvalidOperationException("La plantilla PDF no pudo presentar todos los datos de la Ejecución.");
            ct.ThrowIfCancellationRequested();
            var title = WebUtility.HtmlEncode(document.Data.Detail.Run.CampaignName);
            var number = WebUtility.HtmlEncode(document.Data.Detail.Run.RunNumber);
            var pdf = await ChromiumPdfOutput.PrintAsync(page, ChromiumPdfOutput.Options(17, 16, 12, 12,
                $"<div style='font-family:Arial;font-size:9px;width:100%;margin:0 12mm;color:#475569'>SATAxis · {title} · {number}</div>",
                "<div style='font-family:Arial;font-size:9px;width:100%;margin:0 12mm;color:#475569'>Detalle de certificación · Página <span class='pageNumber'></span> de <span class='totalPages'></span></div>",
                tagged: true, outline: true), ct);
            ct.ThrowIfCancellationRequested();
            return pdf;
        }
        catch (PlaywrightException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (PlaywrightException exception)
        {
            throw new InvalidOperationException("No se pudo imprimir la certificación. Revise la plantilla y el navegador PDF empaquetado con el Worker.", exception);
        }
        finally { _slot.Release(); }
    }

    public void Dispose() => _slot.Dispose();
}
