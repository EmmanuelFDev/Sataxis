using System.Globalization;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

internal sealed class ReportValuePresenter(ILogger? logger = null)
{
    private static readonly CultureInfo ReportCulture = CultureInfo.GetCultureInfo("es-AR");

    public IReadOnlyDictionary<string, string> PresentRow(
        string reportCode,
        IReadOnlyDictionary<string, string> row,
        IReadOnlyList<string> columns,
        TimeZoneInfo timeZone)
    {
        return columns.ToDictionary(
            column => column,
            column =>
            {
                var schema = ReportColumnSchemaCatalog.Resolve(reportCode, column);
                return Present(reportCode, schema, row.GetValueOrDefault(column), timeZone);
            },
            StringComparer.OrdinalIgnoreCase);
    }

    public string Present(
        string reportCode,
        string column,
        string? rawValue,
        TimeZoneInfo timeZone) =>
        Present(reportCode, ReportColumnSchemaCatalog.Resolve(reportCode, column), rawValue, timeZone);

    public ReportColumnDto Column(string reportCode, string column) =>
        ReportColumnSchemaCatalog.Resolve(reportCode, column).ToDto();

    private string Present(
        string reportCode,
        ReportColumnSchema schema,
        string? rawValue,
        TimeZoneInfo timeZone)
    {
        if (IsEmpty(rawValue)) return schema.EmptyValue;
        var value = rawValue!.Trim();
        if (schema.Key is "accion_recomendada" or "recomendacion"
            && value == CertificationEvaluationEngine.ResolveExternalAccountAndRecapture)
        {
            return CertificationRunIncidentProjector.NextStep(CertificationEvaluationReasonCodes.ExternalAccountAbsent);
        }

        return schema.ValueKind switch
        {
            ReportValueKind.Semantic => PresentSemantic(reportCode, schema, value),
            ReportValueKind.Boolean => PresentBoolean(schema.Key, value),
            ReportValueKind.Date => PresentCalendarDate(reportCode, schema, value),
            ReportValueKind.DateTime => PresentDate(reportCode, schema, value, timeZone),
            ReportValueKind.Number => PresentNumber(reportCode, schema, value),
            ReportValueKind.List => PresentList(value, schema.EmptyValue),
            _ => value.Replace("\u001F", ", ", StringComparison.Ordinal)
        };
    }

    private string PresentSemantic(string reportCode, ReportColumnSchema schema, string value)
    {
        if (schema.ValueDomain.HasValue && ReportPresentationCatalogs.TryGet(schema.ValueDomain.Value, value, out var label))
        {
            return label;
        }

        logger?.LogWarning(
            "Valor semántico desconocido en reporte {ReportCode}, columna {Column}, dominio {Domain}: {RawValue}",
            reportCode,
            schema.Key,
            schema.ValueDomain,
            value);
        return schema.ValueDomain.HasValue
            ? ReportPresentationCatalogs.UnknownLabel(schema.ValueDomain.Value)
            : "Valor no reconocido";
    }

    private static string PresentBoolean(string column, string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        var positive = normalized is "true" or "1" or "sí" or "si" or "activo" or "activa" or "requerido" or "requerida" or "completa" or "completas";
        var negative = normalized is "false" or "0" or "no" or "inactivo" or "inactiva" or "opcional" or "incompleta" or "incompletas";
        if (!positive && !negative) return "No informado";

        return column.ToLowerInvariant() switch
        {
            "privilegiada" => positive ? "Privilegiada" : "Sin privilegio",
            "tecnica" => positive ? "Técnica" : "No técnica",
            "huerfana" => positive ? "Huérfana" : "Vinculada",
            "requerido" => positive ? "Requerido" : "Opcional",
            "permitido" => positive ? "Permitido" : "No permitido",
            "prohibido" => positive ? "Prohibido" : "No prohibido",
            "relaciones_completas" => positive ? "Completas" : "Incompletas",
            "requiere_aprobacion" => positive ? "Requiere aprobación" : "No requiere aprobación",
            "dry_run" => positive ? "Prueba en seco" : "Ejecución real",
            _ => positive ? "Sí" : "No"
        };
    }

    private string PresentDate(string reportCode, ReportColumnSchema schema, string value, TimeZoneInfo timeZone)
    {
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var instant))
        {
            return SystemTimeZoneConversion.ToSystemTime(instant, timeZone).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        }

        logger?.LogWarning(
            "Fecha no válida en reporte {ReportCode}, columna {Column}; se aplicó el valor vacío canónico.",
            reportCode,
            schema.Key);
        return schema.EmptyValue;
    }

    private string PresentCalendarDate(string reportCode, ReportColumnSchema schema, string value)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        logger?.LogWarning(
            "Fecha de calendario no válida en reporte {ReportCode}, columna {Column}; se aplicó el valor vacío canónico.",
            reportCode,
            schema.Key);
        return schema.EmptyValue;
    }

    private string PresentNumber(string reportCode, ReportColumnSchema schema, string value)
    {
        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return number.ToString("0.##", ReportCulture);
        }
        logger?.LogWarning(
            "Número no válido en reporte {ReportCode}, columna {Column}; se aplicó el valor vacío canónico.",
            reportCode,
            schema.Key);
        return schema.EmptyValue;
    }

    private static string PresentList(string value, string emptyValue)
    {
        var values = value
            .Split(new[] { "\u001F", " · " }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => !IsEmpty(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return values.Length == 0 ? emptyValue : string.Join(", ", values);
    }

    private static bool IsEmpty(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var normalized = value.Trim();
        return normalized is "—" or "-"
               || normalized.Equals("null", StringComparison.OrdinalIgnoreCase)
               || normalized.Equals("undefined", StringComparison.OrdinalIgnoreCase)
               || normalized.Equals("N/A", StringComparison.OrdinalIgnoreCase);
    }
}
