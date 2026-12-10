using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace SATAxis.Infrastructure.Services;

internal static partial class ReportWorkbookBuilder
{
    internal static async Task WriteSimpleAsync(Stream output, string code, string title,
        IAsyncEnumerable<Dictionary<string, string>> rows, IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> kpis, DateTimeOffset? from, DateTimeOffset? to,
        Func<string, string> columnTitle, Func<string, string, string> presentValue,
        TimeZoneInfo zone, CancellationToken cancellationToken,
        CertificationDetailsStreams? certificationDetails = null)
    {
        if (code.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase))
        {
            if (certificationDetails is null) throw new InvalidOperationException("El reporte de Certificación necesita sus fuentes de detalle para completar el archivo.");
            await WriteCertificationStreamingAsync(output, code, title, rows, certificationDetails, columns, kpis, from, to,
                columnTitle, presentValue, zone, cancellationToken);
            return;
        }
        var definitions = BuildSheets(code, title, [], [], columns, kpis, from, to, columnTitle, presentValue, zone);
        // Los dos listados de Certificación conservan las hojas adicionales
        // vacías del contrato anterior. No contienen capacidades ni hallazgos.
        var certificationList = code.Equals("LIST_CERTIFICATION_CAMPAIGNS", StringComparison.OrdinalIgnoreCase)
            || code.Equals("LIST_CERTIFICATION_RUNS", StringComparison.OrdinalIgnoreCase);
        if (!certificationList && definitions.Any(sheet => sheet.Name is not ("Resumen" or "Resultados")))
            throw new InvalidOperationException("El reporte requiere un escritor de hojas especializadas.");

        var path = Path.Combine(Path.GetTempPath(), "SATAxisReportSheet-" + Guid.NewGuid().ToString("N") + ".xml");
        await using var spool = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        var header = definitions.Single(sheet => sheet.Name == "Resultados").Rows[0];
        var widths = new int[columns.Count];
        var rowCount = 0;
        using (var data = XmlWriter.Create(spool, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), CloseOutput = false, OmitXmlDeclaration = true
        }))
        {
            data.WriteStartElement("sheetData", SpreadsheetNamespace);
            void Append(IReadOnlyList<string> values)
            {
                if (rowCount >= 1_048_576)
                    throw new InvalidOperationException("El resultado supera la capacidad de una hoja de Excel. Seleccione CSV para exportarlo completo.");
                data.WriteStartElement("row", SpreadsheetNamespace);
                data.WriteAttributeString("r", (++rowCount).ToString(CultureInfo.InvariantCulture));
                for (var index = 0; index < columns.Count; index++)
                {
                    var value = values[index];
                    if (value.Length > 32767)
                        throw new InvalidOperationException("Una celda supera la capacidad de Excel. Seleccione CSV para exportar su contenido completo.");
                    widths[index] = Math.Max(widths[index], Math.Min(58,
                        CleanCellValue(value).Split('\n').Select(line => line.Length).DefaultIfEmpty(0).Max()));
                    WriteCell(data, rowCount, index + 1, value, rowCount == 1 ? 1 : 0, columns[index]);
                }
                data.WriteEndElement();
            }
            Append(header);
            await foreach (var row in rows.WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Append(columns.Select(column => presentValue(column, Value(row, column))).ToArray());
            }
            data.WriteEndElement();
        }
        await spool.FlushAsync(cancellationToken);
        spool.Position = 0;
        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteContentTypes(archive, definitions.Count);
        WriteRootRelationships(archive);
        WriteWorkbook(archive, definitions);
        WriteWorkbookRelationships(archive, definitions.Count);
        WriteStyles(archive);
        for (var index = 0; index < definitions.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (definitions[index].Name != "Resultados")
            {
                WriteWorksheet(archive, index + 1, definitions[index]);
                continue;
            }
            using var sheetOutput = archive.CreateEntry($"xl/worksheets/sheet{index + 1}.xml", CompressionLevel.Optimal).Open();
            using var writer = XmlWriter.Create(sheetOutput, new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false
            });
            writer.WriteStartElement("worksheet", SpreadsheetNamespace);
            writer.WriteStartElement("sheetViews", SpreadsheetNamespace);
            writer.WriteStartElement("sheetView", SpreadsheetNamespace);
            writer.WriteAttributeString("workbookViewId", "0");
            if (rowCount > 1)
            {
                writer.WriteStartElement("pane", SpreadsheetNamespace);
                writer.WriteAttributeString("ySplit", "1");
                writer.WriteAttributeString("topLeftCell", "A2");
                writer.WriteAttributeString("activePane", "bottomLeft");
                writer.WriteAttributeString("state", "frozen");
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
            WriteColumns(writer, [widths.Select(width => new string('x', width)).ToArray()]);
            // El fragmento ya fue generado y escapado con XmlWriter. Copiar sus
            // bytes evita analizar otra vez cada celda y mantiene el buffer fijo.
            writer.WriteRaw(string.Empty);
            writer.Flush();
            await spool.CopyToAsync(sheetOutput, 81920, cancellationToken);
            if (columns.Count > 0)
            {
                writer.WriteStartElement("autoFilter", SpreadsheetNamespace);
                writer.WriteAttributeString("ref", $"A1:{ColumnName(columns.Count)}{rowCount}");
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
    }
}
