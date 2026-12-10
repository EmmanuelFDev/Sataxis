using System.Globalization;
using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Operations;

public sealed record ReportExportCapabilitiesDto(
    IReadOnlyList<string> AvailableFormats,
    bool BulkOnly,
    string Message,
    int MaximumDocumentRows,
    long MaximumDocumentCells,
    int MaximumPdfColumns
);

public static class ReportExportCapacity
{
    public const int MaximumDocumentRows = 5_000;
    public const long MaximumDocumentCells = 100_000;
    public const int MaximumPdfColumns = 12;

    private static readonly string[] AllFormats = ["PDF", "HTML", "CSV", "EXCEL", "JSON", "TXT"];
    private static readonly string[] BulkFormats = ["EXCEL", "CSV"];
    private static readonly string[] WideFormats = ["EXCEL", "HTML", "CSV", "JSON", "TXT"];
    private static readonly CultureInfo DisplayCulture = CultureInfo.GetCultureInfo("es-AR");

    public static ReportExportCapabilitiesDto Evaluate(int rowCount, int columnCount)
    {
        var normalizedRows = Math.Max(0, rowCount);
        var normalizedColumns = Math.Max(1, columnCount);
        var cells = (long)normalizedRows * normalizedColumns;
        var pdfUnavailable = normalizedColumns > MaximumPdfColumns;
        var volumeRequiresBulkFormat = ExceedsDocumentVolume(normalizedRows, normalizedColumns);
        var restricted = pdfUnavailable || volumeRequiresBulkFormat;
        var message = volumeRequiresBulkFormat
            ? $"El reporte contiene {normalizedRows.ToString("N0", DisplayCulture)} registros y {cells.ToString("N0", DisplayCulture)} celdas. Para este volumen sólo están disponibles Excel o CSV."
            : pdfUnavailable
                ? $"La selección contiene {normalizedColumns.ToString("N0", DisplayCulture)} columnas. El formato PDF admite hasta {MaximumPdfColumns}. Podés usar otro formato o reducir la selección."
                : string.Empty;

        return new ReportExportCapabilitiesDto(
            volumeRequiresBulkFormat ? BulkFormats : pdfUnavailable ? WideFormats : AllFormats,
            restricted,
            message,
            MaximumDocumentRows,
            MaximumDocumentCells,
            MaximumPdfColumns);
    }

    public static void EnsureAvailable(string format, int rowCount, int columnCount)
    {
        var normalizedFormat = (format ?? string.Empty).Trim().ToUpperInvariant();
        var capacity = Evaluate(rowCount, columnCount);
        if (capacity.AvailableFormats.Contains(normalizedFormat, StringComparer.OrdinalIgnoreCase)) return;
        var pdfTooWide = normalizedFormat == "PDF" && columnCount > MaximumPdfColumns
            && !ExceedsDocumentVolume(Math.Max(0, rowCount), Math.Max(1, columnCount));

        throw new SataxisExecutionException(
            pdfTooWide
                ? "RPT_EXPORT_PDF_TOO_WIDE"
                : "RPT_EXPORT_REQUIRES_BULK_FORMAT",
            capacity.Message,
            retryable: false,
            userAction: pdfTooWide
                ? $"Use Excel, HTML, CSV, JSON o Texto, o reduzca la selección a {MaximumPdfColumns} columnas o menos."
                : "Seleccione Excel o CSV, o aplique filtros para reducir el volumen del reporte.");
    }

    private static bool ExceedsDocumentVolume(int rows, int columns)
        => rows > MaximumDocumentRows || (long)rows * columns > MaximumDocumentCells;
}
