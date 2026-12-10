using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;

namespace SATAxis.Infrastructure.Services;

internal static partial class ReportWorkbookBuilder
{
    public const string Base64Prefix = "base64:";
    public const string CertificationCapabilitiesSnapshotKey = "__certificationCapabilitiesSnapshotJson";

    private const string SpreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationshipNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly CultureInfo ReportCulture = CultureInfo.GetCultureInfo("es-AR");
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static string BuildBase64(
        string code,
        string title,
        IReadOnlyList<Dictionary<string, string>> sourceRows,
        IReadOnlyList<Dictionary<string, string>> presentedRows,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> kpis,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        Func<string, string> columnTitle,
        Func<string, string, string> presentValue,
        TimeZoneInfo systemTimeZone
    )
    {
        var sheets = BuildSheets(code, title, sourceRows, presentedRows, columns, kpis, dateFrom, dateTo, columnTitle, presentValue, systemTimeZone);
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteContentTypes(archive, sheets.Count);
            WriteRootRelationships(archive);
            WriteWorkbook(archive, sheets);
            WriteWorkbookRelationships(archive, sheets.Count);
            WriteStyles(archive);
            for (var index = 0; index < sheets.Count; index++)
            {
                WriteWorksheet(archive, index + 1, sheets[index]);
            }
        }
        return Base64Prefix + Convert.ToBase64String(stream.ToArray());
    }

    private static List<WorkbookSheet> BuildSheets(
        string code,
        string title,
        IReadOnlyList<Dictionary<string, string>> sourceRows,
        IReadOnlyList<Dictionary<string, string>> presentedRows,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> kpis,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        Func<string, string> columnTitle,
        Func<string, string, string> presentValue,
        TimeZoneInfo systemTimeZone
    )
    {
        var summaryRows = new List<string[]>
        {
            new[] { "Resumen del reporte", "Valor" },
            new[] { "Reporte", title },
            new[] { "Código", code },
            new[] { "Zona horaria de filtros", systemTimeZone.Id },
            new[] { "Zona horaria de fechas operativas", systemTimeZone.Id },
            new[] { $"Generado ({systemTimeZone.Id})", FormatDate(DateTimeOffset.UtcNow, systemTimeZone) },
            new[] { $"Desde ({systemTimeZone.Id})", FormatDate(dateFrom, systemTimeZone) },
            new[] { $"Hasta ({systemTimeZone.Id})", FormatDate(dateTo, systemTimeZone) }
        };
        summaryRows.AddRange(kpis.Select(kpi => new[] { ReportKpiLabel(kpi.Key), kpi.Value }));

        var resultRows = new List<string[]> { columns.Select(column => ReportRowOrdering.IsInstant(column) ? $"{columnTitle(column)} ({systemTimeZone.Id})" : columnTitle(column)).ToArray() };
        resultRows.AddRange(presentedRows.Select(row => columns.Select(column => Value(row, column)).ToArray()));
        var normalizedCode = (code ?? string.Empty).ToUpperInvariant();
        var sheets = new List<WorkbookSheet>();
        if (!normalizedCode.StartsWith("LIST_", StringComparison.Ordinal))
        {
            sheets.Add(new WorkbookSheet("Resumen", summaryRows, true));
        }
        sheets.Add(new WorkbookSheet("Resultados", resultRows, true, columns));

        if (!normalizedCode.Contains("CERT", StringComparison.Ordinal)
            || normalizedCode.Contains("DEV", StringComparison.Ordinal))
        {
            return sheets;
        }

        sheets.Add(new WorkbookSheet("Capacidades efectivas", BuildCapabilityRows(sourceRows, presentValue), true));
        sheets.Add(new WorkbookSheet("Cuentas sin Identidad", BuildOrphanRows(sourceRows), true));
        sheets.Add(new WorkbookSheet("Desvíos", BuildFindingRows(sourceRows), true));
        sheets.Add(new WorkbookSheet("Fuentes consultadas", BuildEvidenceSourceRows(sourceRows), true));
        return sheets;
    }

    private static List<string[]> BuildCapabilityRows(
        IReadOnlyList<Dictionary<string, string>> rows,
        Func<string, string, string> presentValue
    )
    {
        var result = new List<string[]>
        {
            new[]
            {
                "Identidad", "Legajo", "Cuenta", "Plataforma", "Aplicación", "Tipo de objetivo", "Código del objetivo",
                "Objetivo certificable", "Permiso Técnico", "Código del Permiso", "Naturaleza", "Rol aportante",
                "Rutas de procedencia", "Criticidad", "Evidencia estructural", "Versión de evaluación"
            }
        };

        foreach (var row in rows)
        {
            foreach (var capability in ParseCapabilities(RawValue(row, CertificationCapabilitiesSnapshotKey)))
            {
                var paths = capability.Paths ?? Array.Empty<IReadOnlyList<CertificationTechnicalRolePathStep>>();
                var routeLabels = paths
                    .Where(path => path.Count > 0)
                    .Select(path => string.Join(" → ", path.Select(step => FirstText(step.Name, step.Code, step.TechnicalRoleId.ToString()))))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var contributingRoles = paths
                    .Where(path => path.Count > 0)
                    .Select(path => FirstText(path[^1].Name, path[^1].Code, path[^1].TechnicalRoleId.ToString()))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                result.Add(new[]
                {
                    Value(row, "persona"),
                    Value(row, "legajo"),
                    Value(row, "cuenta"),
                    Value(row, "plataforma_tecnica"),
                    Value(row, "aplicacion"),
                    Value(row, "tipo_objetivo"),
                    Value(row, "codigo_objetivo"),
                    Value(row, "objetivo_certificable", "acceso"),
                    FirstText(capability.Name, capability.Code),
                    capability.Code,
                    CapabilityNature(paths),
                    contributingRoles.Length == 0 ? "—" : string.Join(" | ", contributingRoles),
                    routeLabels.Length == 0 ? "Asignación directa" : string.Join(" | ", routeLabels),
                    presentValue("criticidad", capability.Criticality),
                    Value(row, "estado_evidencia"),
                    Value(row, "version_evaluacion")
                });
            }
        }

        return result;
    }

    private static IReadOnlyList<CertificationEffectiveCapabilitySnapshot> ParseCapabilities(
        string json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<CertificationEffectiveCapabilitySnapshot>();
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<List<CertificationEffectiveCapabilitySnapshot>>(json, SnapshotJsonOptions);
            return parsed ?? (IReadOnlyList<CertificationEffectiveCapabilitySnapshot>)Array.Empty<CertificationEffectiveCapabilitySnapshot>();
        }
        catch (JsonException)
        {
            return Array.Empty<CertificationEffectiveCapabilitySnapshot>();
        }
    }

    private static string CapabilityNature(
        IReadOnlyList<IReadOnlyList<CertificationTechnicalRolePathStep>> paths
    )
    {
        if (paths.Count == 0)
        {
            return "Directa";
        }
        var relationKinds = paths.SelectMany(path => path)
            .Select(step => step.RelationKindToNext)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var labels = new List<string>();
        if (paths.Any(path => path.Count == 0))
        {
            labels.Add("Directa");
        }
        if (paths.Any(path => path.Count > 0 && path.All(step => string.IsNullOrWhiteSpace(step.RelationKindToNext))))
        {
            labels.Add("Directa en el Rol Técnico");
        }
        if (relationKinds.Contains("InheritsFrom"))
        {
            labels.Add("Heredada");
        }
        if (relationKinds.Contains("Contains"))
        {
            labels.Add("Contenida");
        }
        return labels.Count == 0 ? "Derivada" : string.Join(" / ", labels.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static List<string[]> BuildOrphanRows(
        IReadOnlyList<Dictionary<string, string>> rows
    )
    {
        var result = new List<string[]>
        {
            new[] { "Plataforma", "Aplicación", "Cuenta", "Acceso", "Resultado", "Hallazgo", "Severidad", "Evidencia" }
        };
        result.AddRange(rows.Where(IsOrphan).Select(row => new[]
        {
            Value(row, "plataforma_tecnica"),
            Value(row, "aplicacion"),
            Value(row, "cuenta"),
            Value(row, "acceso"),
            Value(row, "resultado"),
            Value(row, "hallazgo"),
            Value(row, "severidad"),
            Value(row, "evidencia")
        }));
        return result;
    }

    private static List<string[]> BuildFindingRows(
        IReadOnlyList<Dictionary<string, string>> rows
    )
    {
        var result = new List<string[]>
        {
            new[] { "Plataforma", "Aplicación", "Identidad o Cuenta", "Legajo", "Cuenta", "Acceso", "Resultado", "Hallazgo", "Severidad", "Acción recomendada" }
        };
        result.AddRange(rows.Where(HasFinding).Select(row => new[]
        {
            Value(row, "plataforma_tecnica"),
            Value(row, "aplicacion"),
            IsOrphan(row) ? Value(row, "cuenta") : Value(row, "persona"),
            Value(row, "legajo"),
            Value(row, "cuenta"),
            Value(row, "acceso"),
            Value(row, "resultado"),
            Value(row, "hallazgo"),
            Value(row, "severidad"),
            Value(row, "accion_recomendada")
        }));
        return result;
    }

    private static List<string[]> BuildEvidenceSourceRows(
        IReadOnlyList<Dictionary<string, string>> rows
    )
    {
        var result = new List<string[]> { new[] { "Ejecución", "Fuente consultada" } };
        var sources = rows
            .SelectMany(row => SplitValues(Value(row, "fuentes_ejecucion"))
                .Select(source => new { RunId = Value(row, "runId", "run_id"), Source = source }))
            .Where(value => !IsEmpty(value.Source))
            .DistinctBy(value => $"{value.RunId}\u001F{value.Source}", StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value.RunId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(value => value.Source, StringComparer.OrdinalIgnoreCase);
        result.AddRange(sources.Select(value => new[] { value.RunId, value.Source }));
        return result;
    }

    internal static bool IsOrphan(
        IReadOnlyDictionary<string, string> row
    )
    {
        return Value(row, "tipo_fila").Equals("Cuenta sin Identidad", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasFinding(
        IReadOnlyDictionary<string, string> row
    )
    {
        var result = Value(row, "resultado_codigo");
        if (result.Equals("Compliant", StringComparison.OrdinalIgnoreCase)
            || result.Equals("NotApplicable", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return !IsEmpty(Value(row, "hallazgo"));
    }

    private static List<string> SplitValues(
        string value
    )
    {
        return (value ?? string.Empty)
            .Split(new[] { "\u001F", " · " }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => !IsEmpty(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Value(
        IReadOnlyDictionary<string, string> row,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (row.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Replace("\u001F", " · ", StringComparison.Ordinal);
            }
        }
        return "—";
    }

    private static string RawValue(
        IReadOnlyDictionary<string, string> row,
        string key
    )
    {
        return row.TryGetValue(key, out var value) ? value ?? string.Empty : string.Empty;
    }

    private static string FirstText(
        params string?[] values
    )
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? "—";
    }

    private static bool IsEmpty(
        string value
    )
    {
        return string.IsNullOrWhiteSpace(value) || value == "—";
    }

    private static string FormatDate(
        DateTimeOffset? value,
        TimeZoneInfo systemTimeZone
    )
    {
        return value.HasValue ? SystemTimeZoneConversion.ToSystemTime(value.Value, systemTimeZone).ToString("yyyy-MM-dd HH:mm:ss zzz") : "—";
    }

    private static void WriteContentTypes(
        ZipArchive archive,
        int sheetCount
    )
    {
        using var writer = CreateWriter(archive, "[Content_Types].xml");
        writer.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
        WriteType(writer, "Default", "Extension", "rels", "ContentType", "application/vnd.openxmlformats-package.relationships+xml");
        WriteType(writer, "Default", "Extension", "xml", "ContentType", "application/xml");
        WriteType(writer, "Override", "PartName", "/xl/workbook.xml", "ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
        WriteType(writer, "Override", "PartName", "/xl/styles.xml", "ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        for (var index = 1; index <= sheetCount; index++)
        {
            WriteType(writer, "Override", "PartName", $"/xl/worksheets/sheet{index}.xml", "ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
        }
        writer.WriteEndElement();
    }

    private static void WriteType(
        XmlWriter writer,
        string element,
        string firstName,
        string firstValue,
        string secondName,
        string secondValue
    )
    {
        writer.WriteStartElement(element);
        writer.WriteAttributeString(firstName, firstValue);
        writer.WriteAttributeString(secondName, secondValue);
        writer.WriteEndElement();
    }

    private static void WriteRootRelationships(
        ZipArchive archive
    )
    {
        using var writer = CreateWriter(archive, "_rels/.rels");
        writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
        WriteRelationship(writer, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
        writer.WriteEndElement();
    }

    private static void WriteWorkbook(
        ZipArchive archive,
        IReadOnlyList<WorkbookSheet> sheets
    )
    {
        using var writer = CreateWriter(archive, "xl/workbook.xml");
        writer.WriteStartElement("workbook", SpreadsheetNamespace);
        writer.WriteAttributeString("xmlns", "r", null, OfficeRelationshipNamespace);
        writer.WriteStartElement("sheets", SpreadsheetNamespace);
        for (var index = 0; index < sheets.Count; index++)
        {
            writer.WriteStartElement("sheet", SpreadsheetNamespace);
            writer.WriteAttributeString("name", SanitizeSheetName(sheets[index].Name));
            writer.WriteAttributeString("sheetId", (index + 1).ToString());
            writer.WriteAttributeString("r", "id", OfficeRelationshipNamespace, $"rId{index + 1}");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteWorkbookRelationships(
        ZipArchive archive,
        int sheetCount
    )
    {
        using var writer = CreateWriter(archive, "xl/_rels/workbook.xml.rels");
        writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
        for (var index = 1; index <= sheetCount; index++)
        {
            WriteRelationship(writer, $"rId{index}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{index}.xml");
        }
        WriteRelationship(writer, $"rId{sheetCount + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
        writer.WriteEndElement();
    }

    private static void WriteRelationship(
        XmlWriter writer,
        string id,
        string type,
        string target
    )
    {
        writer.WriteStartElement("Relationship", PackageRelationshipNamespace);
        writer.WriteAttributeString("Id", id);
        writer.WriteAttributeString("Type", type);
        writer.WriteAttributeString("Target", target);
        writer.WriteEndElement();
    }

    private static void WriteStyles(
        ZipArchive archive
    )
    {
        const string styles = """
            <?xml version="1.0" encoding="utf-8"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <numFmts count="2"><numFmt numFmtId="164" formatCode="yyyy-mm-dd"/><numFmt numFmtId="165" formatCode="yyyy-mm-dd hh:mm:ss"/></numFmts>
              <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font></fonts>
              <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF1F4E78"/><bgColor indexed="64"/></patternFill></fill></fills>
              <borders count="2"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style="thin"><color rgb="FFD9E2EC"/></left><right style="thin"><color rgb="FFD9E2EC"/></right><top style="thin"><color rgb="FFD9E2EC"/></top><bottom style="thin"><color rgb="FFD9E2EC"/></bottom><diagonal/></border></borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="5"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf></cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """;
        var entry = archive.CreateEntry("xl/styles.xml", CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(styles);
    }

    private static void WriteWorksheet(
        ZipArchive archive,
        int sheetNumber,
        WorkbookSheet sheet
    )
    {
        using var writer = CreateWriter(archive, $"xl/worksheets/sheet{sheetNumber}.xml");
        writer.WriteStartElement("worksheet", SpreadsheetNamespace);
        writer.WriteStartElement("sheetViews", SpreadsheetNamespace);
        writer.WriteStartElement("sheetView", SpreadsheetNamespace);
        writer.WriteAttributeString("workbookViewId", "0");
        if (sheet.FreezeHeader && sheet.Rows.Count > 1)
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
        WriteColumns(writer, sheet.Rows);
        writer.WriteStartElement("sheetData", SpreadsheetNamespace);
        for (var rowIndex = 0; rowIndex < sheet.Rows.Count; rowIndex++)
        {
            writer.WriteStartElement("row", SpreadsheetNamespace);
            writer.WriteAttributeString("r", (rowIndex + 1).ToString());
            var row = sheet.Rows[rowIndex];
            for (var columnIndex = 0; columnIndex < row.Length; columnIndex++)
            {
                var columnKey = sheet.ColumnKeys?.ElementAtOrDefault(columnIndex);
                if (sheet.Name == "Resumen" && columnIndex == 1
                    && (row[0].StartsWith("Generado (", StringComparison.Ordinal)
                        || row[0].StartsWith("Desde (", StringComparison.Ordinal)
                        || row[0].StartsWith("Hasta (", StringComparison.Ordinal))) columnKey = "fecha";
                WriteCell(writer, rowIndex + 1, columnIndex + 1, row[columnIndex], rowIndex == 0 ? 1 : 0, columnKey);
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        if (sheet.Rows.Count > 0 && sheet.Rows[0].Length > 0)
        {
            writer.WriteStartElement("autoFilter", SpreadsheetNamespace);
            writer.WriteAttributeString("ref", $"A1:{ColumnName(sheet.Rows[0].Length)}{Math.Max(1, sheet.Rows.Count)}");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static void WriteColumns(
        XmlWriter writer,
        IReadOnlyList<string[]> rows
    )
    {
        var columnCount = rows.Count == 0 ? 0 : rows.Max(row => row.Length);
        if (columnCount == 0)
        {
            return;
        }
        writer.WriteStartElement("cols", SpreadsheetNamespace);
        for (var index = 0; index < columnCount; index++)
        {
            var width = rows
                .Select(row => index < row.Length
                    ? CleanCellValue(row[index]).Split('\n').Select(line => line.Length).DefaultIfEmpty(0).Max()
                    : 0)
                .DefaultIfEmpty(0)
                .Max();
            writer.WriteStartElement("col", SpreadsheetNamespace);
            writer.WriteAttributeString("min", (index + 1).ToString());
            writer.WriteAttributeString("max", (index + 1).ToString());
            writer.WriteAttributeString("width", Math.Min(60, Math.Max(12, width + 2)).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("customWidth", "1");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static void WriteCell(
        XmlWriter writer,
        int row,
        int column,
        string value,
        int style,
        string? columnKey
    )
    {
        writer.WriteStartElement("c", SpreadsheetNamespace);
        writer.WriteAttributeString("r", $"{ColumnName(column)}{row}");
        if (style == 0 && columnKey is not null)
        {
            string? number = null;
            if (ReportRowOrdering.IsNumber(columnKey) && decimal.TryParse(value, NumberStyles.Number, ReportCulture, out var quantity))
                number = quantity.ToString(CultureInfo.InvariantCulture);
            else if (ReportRowOrdering.IsCalendarDate(columnKey) && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year >= 1900)
            {
                number = date.ToDateTime(TimeOnly.MinValue).ToOADate().ToString(CultureInfo.InvariantCulture);
                style = 2;
            }
            else if (ReportRowOrdering.IsInstant(columnKey) && DateTimeOffset.TryParseExact(value, "yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant) && instant.UtcDateTime.Year >= 1900)
            {
                number = instant.DateTime.ToOADate().ToString("R", CultureInfo.InvariantCulture);
                style = 3;
            }
            if (number is not null)
            {
                writer.WriteAttributeString("t", "n");
                if (style != 0) writer.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
                writer.WriteElementString("v", SpreadsheetNamespace, number);
                writer.WriteEndElement();
                return;
            }
        }
        var cleanedValue = CleanCellValue(value);
        if (style == 0 && (cleanedValue.Contains('\n')
            || columnKey is "campos_modificados" or "antes" or "despues" or "usuario"))
        {
            style = 4;
        }
        writer.WriteAttributeString("t", "inlineStr");
        if (style > 0)
        {
            writer.WriteAttributeString("s", style.ToString());
        }
        writer.WriteStartElement("is", SpreadsheetNamespace);
        writer.WriteStartElement("t", SpreadsheetNamespace);
        writer.WriteAttributeString("xml", "space", null, "preserve");
        writer.WriteString(cleanedValue);
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static string ColumnName(
        int column
    )
    {
        var name = string.Empty;
        while (column > 0)
        {
            column--;
            name = (char)('A' + column % 26) + name;
            column /= 26;
        }
        return name;
    }

    private static string ReportKpiLabel(string key) =>
        key.Equals("Personas", StringComparison.OrdinalIgnoreCase) ? "Identidades" : key;

    private static string CleanCellValue(
        string? value
    )
    {
        var text = (value ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var builder = new StringBuilder(Math.Min(text.Length, 32767));
        foreach (var character in text)
        {
            if (builder.Length >= 32767)
            {
                break;
            }
            if (XmlConvert.IsXmlChar(character))
            {
                builder.Append(character);
            }
        }
        return builder.ToString();
    }

    private static string SanitizeSheetName(
        string value
    )
    {
        var invalid = new[] { '[', ']', ':', '*', '?', '/', '\\' };
        var sanitized = new string(value.Select(character => invalid.Contains(character) ? ' ' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "Hoja" : sanitized[..Math.Min(31, sanitized.Length)];
    }

    private static XmlWriter CreateWriter(
        ZipArchive archive,
        string path
    )
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        return XmlWriter.Create(entry.Open(), new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            CloseOutput = true
        });
    }

    private sealed record WorkbookSheet(
        string Name,
        List<string[]> Rows,
        bool FreezeHeader,
        IReadOnlyList<string>? ColumnKeys = null
    );
}
