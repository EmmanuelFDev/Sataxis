using ExcelDataReader;
using System.IO.Compression;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed class ReportWorkbookPreviewService(IReportArtifactStore artifacts, IReportService? reports = null) : IReportWorkbookPreviewService
{
    private const long MaximumPreviewFileBytes = 1_073_741_824;
    private static readonly SemaphoreSlim PreviewSlot = new(1, 1);
    static ReportWorkbookPreviewService() =>
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    public async Task<ReportWorkbookPreviewDto> ReadAsync(
        ReportRun run,
        int sheetIndex,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await PreviewSlot.WaitAsync(cancellationToken);
        try { return await ReadCoreAsync(run, sheetIndex, page, pageSize, cancellationToken); }
        finally { PreviewSlot.Release(); }
    }

    private async Task<ReportWorkbookPreviewDto> ReadCoreAsync(
        ReportRun run, int sheetIndex, int page, int pageSize, CancellationToken cancellationToken)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        Stream? stream;
        if (run.Content.StartsWith("artifact:", StringComparison.Ordinal))
        {
            stream = await artifacts.OpenReadAsync(run.Content, cancellationToken);
            if (stream is null) throw new FileNotFoundException("El archivo generado ya no está disponible.");
        }
        else if (run.Content.StartsWith("base64:", StringComparison.Ordinal))
        {
            try { stream = new MemoryStream(Convert.FromBase64String(run.Content[7..]), writable: false); }
            catch (FormatException exception) { throw new InvalidDataException("El archivo Excel guardado no es válido.", exception); }
        }
        else if (run.Content.StartsWith("database:", StringComparison.Ordinal) && reports is not null)
        {
            stream = await reports.OpenRunContentAsync(run.PublicId, cancellationToken);
            if (stream is null) throw new FileNotFoundException("El archivo generado ya no está disponible.");
        }
        else
        {
            throw new InvalidDataException("La ejecución no contiene un archivo Excel binario.");
        }

        await using (stream)
        await using (var seekable = await OpenSeekablePreviewAsync(stream, cancellationToken))
        using (var reader = ExcelReaderFactory.CreateReader(seekable ?? stream))
        {
            var names = new List<string>();
            var rows = new List<IReadOnlyList<string>>();
            var total = 0;
            var columnCount = 0;
            long characters = 0;
            var index = 0;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                names.Add(reader.Name);
                if (names.Count > 64) throw new InvalidDataException("El libro supera el límite de hojas de la vista. Descargue el archivo completo.");
                if (index == sheetIndex)
                {
                    total = reader.RowCount;
                    columnCount = reader.FieldCount;
                    if (columnCount > 256) throw new InvalidDataException("La hoja supera el límite de columnas de la vista. Descargue el archivo completo.");
                    var first = (long)(page - 1) * pageSize;
                    var last = first + pageSize;
                    var rowIndex = 0;
                    while (reader.Read())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (rowIndex >= first && rowIndex < last)
                        {
                            var values = Enumerable.Range(0, columnCount)
                                .Select(column => Convert.ToString(reader.GetValue(column), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty)
                                .ToArray();
                            characters += values.Sum(value => (long)value.Length);
                            if (characters > 2_097_152) throw new InvalidDataException("La página supera el límite de 4 MiB. Reduzca su tamaño o descargue el archivo completo.");
                            rows.Add(values);
                        }
                        rowIndex++;
                        if (rowIndex >= last) break;
                    }
                }
                index++;
            } while (reader.NextResult());

            if (sheetIndex < 0 || sheetIndex >= names.Count)
                throw new ArgumentOutOfRangeException(nameof(sheetIndex), "La hoja solicitada no existe.");
            return new ReportWorkbookPreviewDto(names, sheetIndex, page, pageSize, total, columnCount, rows);
        }
    }

    private static async Task<FileStream?> OpenSeekablePreviewAsync(Stream source, CancellationToken ct)
    {
        FileStream? spool = null;
        try
        {
            Stream input = source;
            if (!source.CanSeek)
            {
                spool = new FileStream(Path.Combine(Path.GetTempPath(), "SATAxisReportPreview-" + Guid.NewGuid().ToString("N") + ".xlsx"),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                var buffer = new byte[81920]; long total = 0; int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    if (total > MaximumPreviewFileBytes) throw new InvalidDataException("El archivo supera la capacidad de vista previa. Descargue el archivo completo.");
                    await spool.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                await spool.FlushAsync(ct); spool.Position = 0; input = spool;
            }
            if (input.Length > MaximumPreviewFileBytes) throw new InvalidDataException("El archivo supera la capacidad de vista previa. Descargue el archivo completo.");
            var first = input.ReadByte(); var second = input.ReadByte(); input.Position = 0;
            if (first == 'P' && second == 'K')
            {
                using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
                if (archive.Entries.Count > 128 || archive.Entries.Where(entry => entry.FullName.Equals("xl/sharedStrings.xml", StringComparison.OrdinalIgnoreCase)).Sum(entry => entry.Length) > 16_777_216
                    || archive.Entries.Where(entry => entry.FullName.Equals("xl/styles.xml", StringComparison.OrdinalIgnoreCase)).Sum(entry => entry.Length) > 1_048_576)
                    throw new InvalidDataException("El libro supera la capacidad de metadatos de la vista previa. Descargue el archivo completo.");
            }
            else if (input.Length > 16_777_216)
                throw new InvalidDataException("El formato histórico supera la capacidad de vista previa. Descargue el archivo completo.");
            input.Position = 0; return spool;
        }
        catch { if (spool is not null) await spool.DisposeAsync(); throw; }
    }
}
