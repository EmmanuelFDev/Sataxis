using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace SATAxis.Infrastructure.Services;

internal static partial class ReportWorkbookBuilder
{
    internal sealed record CertificationDetailsStreams(
        IAsyncEnumerable<Dictionary<string, string>> Capabilities,
        IAsyncEnumerable<Dictionary<string, string>> Orphans,
        IAsyncEnumerable<Dictionary<string, string>> Findings,
        IAsyncEnumerable<Dictionary<string, string>> Sources,
        bool DetailsFromMainRows = false);

    private static async Task WriteCertificationStreamingAsync(Stream output, string code, string title,
        IAsyncEnumerable<Dictionary<string, string>> rows, CertificationDetailsStreams details,
        IReadOnlyList<string> columns, IReadOnlyDictionary<string, string> kpis, DateTimeOffset? from, DateTimeOffset? to,
        Func<string, string> columnTitle, Func<string, string, string> presentValue, TimeZoneInfo zone, CancellationToken ct)
    {
        var definitions = BuildSheets(code, title, [], [], columns, kpis, from, to, columnTitle, presentValue, zone);
        var spools = new Dictionary<string, CertificationSheetSpool>(StringComparer.Ordinal);
        try
        {
            foreach (var sheet in definitions.Where(sheet => sheet.Name != "Resumen"))
                spools.Add(sheet.Name, new CertificationSheetSpool(sheet.Rows[0], sheet.ColumnKeys));
            await foreach (var row in rows.WithCancellation(ct))
            {
                ct.ThrowIfCancellationRequested();
                spools["Resultados"].Append(columns.Select(column => presentValue(column, Value(row, column))).ToArray());
                if (details.DetailsFromMainRows)
                {
                    // La fila canónica completa alimenta sus hojas en una sola
                    // pasada. Las columnas visibles sólo limitan Resultados.
                    foreach (var detail in BuildCapabilityRows([row], presentValue).Skip(1)) spools["Capacidades efectivas"].Append(detail);
                    foreach (var detail in BuildOrphanRows([row]).Skip(1)) spools["Cuentas sin Identidad"].Append(detail);
                    foreach (var detail in BuildFindingRows([row]).Skip(1)) spools["Desvíos"].Append(detail);
                }
            }
            // Cada lector terminó antes de abrir el siguiente. Las hojas reciben
            // sólo los registros y campos que necesitan, dentro del mismo Snapshot.
            if (!details.DetailsFromMainRows)
            {
                await foreach (var row in details.Capabilities.WithCancellation(ct))
                    foreach (var detail in BuildCapabilityRows([row], presentValue).Skip(1)) spools["Capacidades efectivas"].Append(detail);
                await foreach (var row in details.Orphans.WithCancellation(ct))
                    foreach (var detail in BuildOrphanRows([row]).Skip(1)) spools["Cuentas sin Identidad"].Append(detail);
                await foreach (var row in details.Findings.WithCancellation(ct))
                    foreach (var detail in BuildFindingRows([row]).Skip(1)) spools["Desvíos"].Append(detail);
            }
            await foreach (var source in details.Sources.WithCancellation(ct))
                foreach (var detail in BuildEvidenceSourceRows([source]).Skip(1)) spools["Fuentes consultadas"].Append(detail);
            foreach (var spool in spools.Values) await spool.FinishAsync(ct);
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            WriteContentTypes(archive, definitions.Count); WriteRootRelationships(archive); WriteWorkbook(archive, definitions);
            WriteWorkbookRelationships(archive, definitions.Count); WriteStyles(archive);
            for (var index = 0; index < definitions.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                if (spools.TryGetValue(definitions[index].Name, out var spool)) await spool.WriteToArchiveAsync(archive, index + 1, ct);
                else WriteWorksheet(archive, index + 1, definitions[index]);
            }
        }
        finally { foreach (var spool in spools.Values) await spool.DisposeAsync(); }
    }

    private sealed class CertificationSheetSpool : IAsyncDisposable
    {
        private readonly FileStream _stream;
        private readonly XmlWriter _writer;
        private readonly IReadOnlyList<string>? _keys;
        private readonly int[] _widths;
        private int _rows;
        private bool _finished;

        internal CertificationSheetSpool(IReadOnlyList<string> header, IReadOnlyList<string>? keys)
        {
            var path = Path.Combine(Path.GetTempPath(), "SATAxisCertificationSheet-" + Guid.NewGuid().ToString("N") + ".xml");
            _stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
            _writer = XmlWriter.Create(_stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false, OmitXmlDeclaration = true });
            _keys = keys; _widths = new int[header.Count];
            _writer.WriteStartElement("sheetData", SpreadsheetNamespace); Append(header);
        }

        internal void Append(IReadOnlyList<string> values)
        {
            if (_rows >= 1_048_576) throw new InvalidOperationException("Una hoja de Certificación supera la capacidad de Excel. Solicite CSV o reduzca el alcance.");
            _writer.WriteStartElement("row", SpreadsheetNamespace); _writer.WriteAttributeString("r", (++_rows).ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < _widths.Length; index++)
            {
                var value = values[index];
                if (value.Length > 32767) throw new InvalidOperationException("Una celda supera la capacidad de Excel. Seleccione CSV para exportar su contenido completo.");
                _widths[index] = Math.Max(_widths[index], Math.Min(58, CleanCellValue(value).Split('\n').Select(line => line.Length).DefaultIfEmpty(0).Max()));
                WriteCell(_writer, _rows, index + 1, value, _rows == 1 ? 1 : 0, _keys is not null ? _keys[index] : null);
            }
            _writer.WriteEndElement();
        }

        internal async Task FinishAsync(CancellationToken ct)
        {
            if (_finished) return;
            _writer.WriteEndElement(); _writer.Dispose(); _finished = true;
            await _stream.FlushAsync(ct); _stream.Position = 0;
        }

        internal async Task WriteToArchiveAsync(ZipArchive archive, int index, CancellationToken ct)
        {
            using var output = archive.CreateEntry($"xl/worksheets/sheet{index}.xml", CompressionLevel.Optimal).Open();
            using var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false });
            writer.WriteStartElement("worksheet", SpreadsheetNamespace); writer.WriteStartElement("sheetViews", SpreadsheetNamespace);
            writer.WriteStartElement("sheetView", SpreadsheetNamespace); writer.WriteAttributeString("workbookViewId", "0");
            if (_rows > 1)
            {
                writer.WriteStartElement("pane", SpreadsheetNamespace); writer.WriteAttributeString("ySplit", "1"); writer.WriteAttributeString("topLeftCell", "A2");
                writer.WriteAttributeString("activePane", "bottomLeft"); writer.WriteAttributeString("state", "frozen"); writer.WriteEndElement();
            }
            writer.WriteEndElement(); writer.WriteEndElement();
            WriteColumns(writer, [_widths.Select(width => new string('x', width)).ToArray()]);
            writer.WriteRaw(string.Empty); writer.Flush(); await _stream.CopyToAsync(output, 81920, ct);
            if (_widths.Length > 0)
            {
                writer.WriteStartElement("autoFilter", SpreadsheetNamespace); writer.WriteAttributeString("ref", $"A1:{ColumnName(_widths.Length)}{_rows}"); writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        public async ValueTask DisposeAsync()
        {
            try { if (!_finished) _writer.Dispose(); }
            finally { await _stream.DisposeAsync(); }
        }
    }
}
