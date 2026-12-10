using System.Globalization;
using System.Text.Json;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class ReportRunListOrdering
{
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-AR").CompareInfo;

    public static async Task<IReadOnlyList<ReportRun>> PageAsync(
        IQueryable<ReportRun> query, string field, bool descending, int page, int pageSize, CancellationToken cancellationToken,
        bool useSqlOrdering = false)
    {
        if (useSqlOrdering)
            return await SqlPageAsync(query, field, descending, page, pageSize, cancellationToken);
        // El listado sólo necesita metadatos, incluso para la página solicitada.
        var metadata = await query.Select(row => new SortRow(row.Id, row.ReportCode, row.RunNumber, row.Status, row.FiltersJson))
            .ToListAsync(cancellationToken);
        var sorted = metadata.Select(row => (Row: row, Key: Key(row, field))).ToList();
        sorted.Sort((left, right) =>
        {
            var first = Compare(left.Key.First, right.Key.First, descending);
            if (first != 0) return first;
            var second = Compare(left.Key.Second, right.Key.Second, descending);
            return second != 0 ? second : left.Row.Id.CompareTo(right.Row.Id);
        });
        var ids = sorted.Skip((page - 1) * pageSize).Take(pageSize).Select(item => item.Row.Id).ToArray();
        var rows = await ReportRunMetadataQuery.Select(query.Where(row => ids.Contains(row.Id))).ToDictionaryAsync(row => row.Id, cancellationToken);
        return ids.Where(rows.ContainsKey).Select(id => rows[id]).ToArray();
    }

    private static Task<List<ReportRun>> SqlPageAsync(IQueryable<ReportRun> query, string field, bool descending,
        int page, int size, CancellationToken cancellationToken)
    {
        Expression<Func<ReportRun, string>> first = field switch
        {
            "report" => CaptionKey(entity: false),
            "context" => CaptionKey(entity: true),
            "status" => row => row.Status == "Completed" ? "Completado" : row.Status == "Pending" ? "Pendiente"
                : row.Status == "Running" ? "En ejecución" : row.Status == "Failed" ? "Fallido"
                : row.Status == "Cancelled" ? "Cancelado" : row.Status,
            _ => throw new ArgumentException("El orden del historial no está disponible.")
        };
        Expression<Func<ReportRun, string>> second = field switch
        {
            "report" => row => row.RunNumber,
            "context" => CaptionKey(entity: false),
            _ => _ => ""
        };
        var ordered = query.OrderBy(EmptyKey(first));
        ordered = descending ? ordered.ThenByDescending(SpanishKey(first)) : ordered.ThenBy(SpanishKey(first));
        if (field != "status")
        {
            ordered = ordered.ThenBy(EmptyKey(second));
            ordered = descending ? ordered.ThenByDescending(SpanishKey(second)) : ordered.ThenBy(SpanishKey(second));
        }
        return ReportRunMetadataQuery.Select(ordered.ThenBy(row => row.Id).Skip((page - 1) * size).Take(size))
            .ToListAsync(cancellationToken);
    }

    private static Expression<Func<ReportRun, string>> CaptionKey(bool entity)
    {
        var row = Expression.Parameter(typeof(ReportRun), "row");
        var value = Expression.Coalesce(Expression.Property(row, nameof(ReportRun.ReportCode)), Expression.Constant(""));
        var code = Expression.Call(Expression.Call(value, nameof(string.Trim), Type.EmptyTypes), nameof(string.ToUpper), Type.EmptyTypes);
        var fallback = ReportRunPresentationCatalog.Resolve(null);
        Expression body = Expression.Constant(entity ? fallback.EntityLabel : fallback.ReportName);
        var codes = ReportRunPresentationCatalog.EntityOptions
            .SelectMany(item => ReportRunPresentationCatalog.ReportCodesFor(item.EntityType)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var known in codes)
        {
            var presentation = ReportRunPresentationCatalog.Resolve(known);
            body = Expression.Condition(Expression.Equal(code, Expression.Constant(known.ToUpperInvariant())),
                Expression.Constant(entity ? presentation.EntityLabel : presentation.ReportName), body);
        }
        return Expression.Lambda<Func<ReportRun, string>>(body, row);
    }

    private static Expression<Func<ReportRun, bool>> EmptyKey(Expression<Func<ReportRun, string>> key)
        => Expression.Lambda<Func<ReportRun, bool>>(Expression.OrElse(Expression.Equal(key.Body, Expression.Constant(null, typeof(string))),
            Expression.Equal(Expression.Call(key.Body, nameof(string.Trim), Type.EmptyTypes), Expression.Constant(""))), key.Parameters);

    private static Expression<Func<ReportRun, string>> SpanishKey(Expression<Func<ReportRun, string>> key)
    {
        var method = typeof(RelationalDbFunctionsExtensions).GetMethods()
            .Single(method => method.Name == nameof(RelationalDbFunctionsExtensions.Collate) && method.IsGenericMethodDefinition)
            .MakeGenericMethod(typeof(string));
        return Expression.Lambda<Func<ReportRun, string>>(Expression.Call(method, Expression.Constant(EF.Functions),
            key.Body, Expression.Constant("Modern_Spanish_100_CI_AI")), key.Parameters);
    }

    private static int Compare(string? left, string? right, bool descending)
    {
        var leftEmpty = string.IsNullOrWhiteSpace(left);
        var rightEmpty = string.IsNullOrWhiteSpace(right);
        if (leftEmpty || rightEmpty) return leftEmpty ? rightEmpty ? 0 : 1 : -1;
        var result = Spanish.Compare(left, right, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        return descending ? -result : result;
    }

    private static (string First, string Second) Key(SortRow row, string field)
    {
        if (field == "report") return (ReportName(row.ReportCode), row.RunNumber);
        if (field == "status") return (row.Status switch
        {
            "Completed" => "Completado", "Pending" => "Pendiente", "Running" => "En ejecución",
            "Failed" => "Fallido", "Cancelled" => "Cancelado", _ => row.Status
        }, "");
        if (field == "context")
        {
            var presentation = ReportRunPresentationCatalog.Resolve(row.ReportCode);
            return (presentation.EntityLabel, presentation.ReportName);
        }
        string campaign = "", run = "";
        try
        {
            using var document = JsonDocument.Parse(row.FiltersJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                campaign = FirstString(document.RootElement, "campaignName", "campaign", "customReportName");
                run = FirstString(document.RootElement, "runId", "certificationCampaignRunId");
            }
        }
        catch (JsonException) { }
        return (campaign.Length > 0 ? campaign : ReportName(row.ReportCode),
            run.Length > 0 ? $"Ejecución {run[..Math.Min(8, run.Length)]}" : row.ReportCode);
    }

    private static string FirstString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text)
                return text;
        return "";
    }

    private static string ReportName(string code) => ReportRunPresentationCatalog.Resolve(code).ReportName;

    private sealed record SortRow(long Id, string ReportCode, string RunNumber, string Status, string FiltersJson);
}
