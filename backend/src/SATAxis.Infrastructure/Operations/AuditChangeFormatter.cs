using System.Globalization;
using SATAxis.Application.Auditing;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>
/// Formateador único de cambios de auditoría compartido por /audit, AUD_ACTIVITY y exportaciones.
/// Garantiza orden determinista, nombres traducidos, valores canónicos y ausencia de secretos.
/// </summary>
internal static class AuditChangeFormatter
{
    private const int CompactVisibleChanges = 2;
    private const string EmptyDash = "—";
    private const string EmptyFieldValue = "Sin valor";
    private static readonly CompareInfo SpanishCompare = CultureInfo.GetCultureInfo("es-AR").CompareInfo;

    internal static readonly AuditChangeDetails Empty = new(
        FieldCount: 0,
        Fields: [],
        BeforeLines: [],
        AfterLines: [],
        NaturalFieldsSummary: EmptyDash,
        CompactSummary: EmptyDash,
        FieldsText: EmptyDash,
        BeforeText: EmptyDash,
        AfterText: EmptyDash,
        Presentation: new AuditChangePresentation([], NotificationChangePresentations.Comparison)
    );

    internal static AuditChangeDetails Format(AuditLog log, TimeZoneInfo? timeZone = null)
    {
        if (!AuditActionCatalog.IsDataChange(log))
            return Empty;

        var rawPresentation = ModelChangeReviewProjection.ReadAudit(log);
        return Format(rawPresentation, timeZone);
    }

    internal static AuditChangeDetails Format(AuditChangePresentation presentation, TimeZoneInfo? timeZone = null)
    {
        var effectiveTimeZone = timeZone ?? TimeZoneInfo.Utc;
        var rawFiltered = presentation.Changes
            .Where(change => change.AfterHasValue || !string.IsNullOrWhiteSpace(change.Before))
            .ToArray();
        var filtered = rawFiltered
            .OrderBy(change => NormalizeFieldLabel(change.Field), Comparer<string>.Create(CompareSpanish))
            .ThenBy(change => change.Field, StringComparer.Ordinal)
            .ToArray();

        if (filtered.Length == 0)
            return Empty;

        var fields = new List<string>(filtered.Length);
        var beforeLines = new List<string>(filtered.Length);
        var afterLines = new List<string>(filtered.Length);
        var compactChanges = new List<NotificationChangeDto>(filtered.Length);

        foreach (var change in filtered)
        {
            var field = NormalizeFieldLabel(change.Field);
            var isCreationValue = presentation.ChangePresentation == NotificationChangePresentations.Values || change.IsNewValue;
            var isRemovalValue = presentation.ChangePresentation == NotificationChangePresentations.Removal || !change.AfterHasValue;

            var beforeValue = isCreationValue
                ? EmptyFieldValue
                : NormalizeValue(change.Before, change.ValueType, effectiveTimeZone);
            var afterValue = isRemovalValue
                ? EmptyFieldValue
                : NormalizeValue(change.After, change.ValueType, effectiveTimeZone);

            fields.Add(field);
            beforeLines.Add($"{field}: {beforeValue}");
            afterLines.Add($"{field}: {afterValue}");
            compactChanges.Add(change with
            {
                Field = field,
                Before = beforeValue,
                After = afterValue,
            });
        }

        var naturalSummary = FormatNaturalFieldsSummary(fields);
        var compactSummary = BuildCompactSummary(compactChanges, presentation.ChangePresentation);

        return new AuditChangeDetails(
            FieldCount: fields.Count,
            Fields: fields,
            BeforeLines: beforeLines,
            AfterLines: afterLines,
            NaturalFieldsSummary: naturalSummary,
            CompactSummary: string.IsNullOrWhiteSpace(compactSummary) ? EmptyDash : compactSummary,
            FieldsText: string.Join("\n", fields),
            BeforeText: string.Join("\n", beforeLines),
            AfterText: string.Join("\n", afterLines),
            Presentation: new AuditChangePresentation(rawFiltered, presentation.ChangePresentation)
        );
    }

    internal static string FormatNaturalFieldsSummary(IReadOnlyList<string> fields)
    {
        if (fields.Count == 0) return EmptyDash;
        if (fields.Count == 1) return fields[0];
        if (fields.Count == 2) return $"{fields[0]} y {fields[1]}";
        if (fields.Count == 3) return $"{fields[0]}, {fields[1]} y {fields[2]}";
        var remaining = fields.Count - 3;
        return $"{fields[0]}, {fields[1]}, {fields[2]} y {remaining} más";
    }

    private static string BuildCompactSummary(
        IReadOnlyList<NotificationChangeDto> changes,
        string presentation)
    {
        var visible = changes
            .Take(CompactVisibleChanges)
            .Select(change => FormatCompactItem(change, presentation))
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToArray();
        if (visible.Length == 0) return string.Empty;

        var remaining = Math.Max(0, changes.Count - visible.Length);
        var text = string.Join("; ", visible);
        if (remaining > 0)
            text += remaining == 1 ? "; y 1 cambio más" : $"; y {remaining} cambios más";
        return text;
    }

    private static string FormatCompactItem(NotificationChangeDto change, string presentation)
    {
        var field = change.Field;
        if (presentation == NotificationChangePresentations.Values || change.IsNewValue)
            return change.AfterHasValue ? $"{field}: {change.After}" : string.Empty;
        if (presentation == NotificationChangePresentations.Removal || !change.AfterHasValue)
            return $"{field}: se retiró {change.Before}";
        return $"{field}: {change.Before} → {change.After}";
    }

    private static string NormalizeFieldLabel(string? rawField)
    {
        if (string.IsNullOrWhiteSpace(rawField)) return "Campo";
        return rawField.Trim().Replace(" · ", " - ", StringComparison.Ordinal);
    }

    private static string NormalizeValue(string? raw, string? valueType, TimeZoneInfo timeZone)
    {
        if (string.IsNullOrWhiteSpace(raw)) return EmptyFieldValue;
        var trimmed = raw.Trim();
        if (trimmed is "—" or "-" || trimmed.Equals(EmptyFieldValue, StringComparison.OrdinalIgnoreCase))
            return EmptyFieldValue;

        if (string.Equals(valueType, "DateTime", StringComparison.OrdinalIgnoreCase))
        {
            if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
                return dateOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces, out var instant))
                return SystemTimeZoneConversion.ToSystemTime(instant, timeZone).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        }

        // Dentro de un valor individual con saltos de línea se normaliza con comas y sin separadores ·.
        var segments = trimmed
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(segment => segment.Replace(" · ", ", ", StringComparison.Ordinal))
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .ToArray();

        return segments.Length == 0 ? EmptyFieldValue : string.Join(", ", segments);
    }

    private static int CompareSpanish(string? left, string? right)
        => SpanishCompare.Compare(left ?? string.Empty, right ?? string.Empty, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
}
