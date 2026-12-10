using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace SATAxis.Worker.Reports;

internal static class ChromiumPdfOutput
{
    internal const int MaximumBytes = 128 * 1024 * 1024;
    private const int ChunkBytes = 65536;
    private static readonly SemaphoreSlim RenderSlot = new(1, 1);

    internal static async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        await RenderSlot.WaitAsync(ct);
        return new Lease();
    }

    private sealed class Lease : IDisposable
    {
        private int _released;
        public void Dispose() { if (Interlocked.Exchange(ref _released, 1) == 0) RenderSlot.Release(); }
    }

    internal static Dictionary<string, object> Options(int top, int bottom, int left, int right,
        string header, string footer, bool tagged = false, bool outline = false) => new()
    {
        ["transferMode"] = "ReturnAsStream", ["landscape"] = true, ["printBackground"] = true,
        ["preferCSSPageSize"] = true, ["displayHeaderFooter"] = true, ["scale"] = 1,
        ["paperWidth"] = 8.27, ["paperHeight"] = 11.7,
        // Misma conversión mm -> píxeles -> pulgadas de Playwright 1.63.
        ["marginTop"] = top * 3.78 / 96, ["marginBottom"] = bottom * 3.78 / 96,
        ["marginLeft"] = left * 3.78 / 96, ["marginRight"] = right * 3.78 / 96,
        ["headerTemplate"] = header, ["footerTemplate"] = footer, ["pageRanges"] = "",
        ["generateTaggedPDF"] = tagged, ["generateDocumentOutline"] = outline
    };

    internal static async Task<byte[]> PrintAsync(IPage page, Dictionary<string, object> options, CancellationToken ct)
    {
        var session = await page.Context.NewCDPSessionAsync(page);
        try
        {
            ct.ThrowIfCancellationRequested();
            var result = await session.SendAsync("Page.printToPDF", options);
            var handle = result?.GetProperty("stream").GetString();
            if (string.IsNullOrWhiteSpace(handle))
                throw new InvalidOperationException("El navegador no devolvió un flujo de PDF válido.");
            return await ReadAsync((method, args) => session.SendAsync(method, args), handle, MaximumBytes, ct);
        }
        finally
        {
            try { await session.DetachAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) when (error is PlaywrightException or System.TimeoutException) { }
        }
    }

    internal static async Task<byte[]> ReadAsync(Func<string, Dictionary<string, object>, Task<JsonElement?>> send,
        string handle, int maximumBytes, CancellationToken ct)
    {
        if (maximumBytes < 1 || maximumBytes > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        var path = Path.Combine(Path.GetTempPath(), "SATAxisPdf-" + Guid.NewGuid().ToString("N") + ".tmp");
        await using var spool = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            ChunkBytes, FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        var buffer = new byte[ChunkBytes];
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var response = await send("IO.read", new() { ["handle"] = handle, ["size"] = ChunkBytes });
                if (response is null) throw new InvalidOperationException("El navegador interrumpió el flujo de PDF.");
                var data = response.Value.GetProperty("data").GetString() ?? "";
                var encoded = response.Value.TryGetProperty("base64Encoded", out var encoding) && encoding.GetBoolean();
                int count;
                if (encoded)
                {
                    if (data.Length > 4 * ((ChunkBytes + 2) / 3)
                        || !Convert.TryFromBase64String(data, buffer, out count)) throw Capacity();
                }
                else
                {
                    if (data.Length > ChunkBytes || Encoding.UTF8.GetByteCount(data) > ChunkBytes) throw Capacity();
                    count = Encoding.UTF8.GetBytes(data.AsSpan(), buffer);
                }
                if (spool.Length + count > maximumBytes) throw Capacity();
                await spool.WriteAsync(buffer.AsMemory(0, count), ct);
                if (response.Value.GetProperty("eof").GetBoolean()) break;
                if (count == 0) throw new InvalidOperationException("El navegador no pudo continuar el flujo de PDF.");
            }
            // Reservar el bloque final sólo después de verificar el archivo entero.
            var pdf = GC.AllocateUninitializedArray<byte>(checked((int)spool.Length));
            spool.Position = 0;
            await spool.ReadExactlyAsync(pdf, ct);
            return pdf;
        }
        finally
        {
            try { await send("IO.close", new() { ["handle"] = handle }).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) when (error is PlaywrightException or System.TimeoutException or OperationCanceledException) { }
        }
    }

    private static InvalidOperationException Capacity() => new(
        "El PDF supera la capacidad de salida de 128 MiB. Reduzca el alcance del documento o seleccione CSV/Excel. No se generó una entrega parcial.");
}
