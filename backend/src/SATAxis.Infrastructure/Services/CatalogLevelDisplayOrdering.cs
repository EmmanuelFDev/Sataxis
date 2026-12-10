using System.Linq.Expressions;
using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.Services;

/// <summary>Orden alfabético por el nivel visible, sin convertir la gravedad en una posición.</summary>
internal static class CatalogLevelDisplayOrdering
{
    internal static (string Label, bool Known, bool Empty) SortValues(string? value)
    {
        var raw = (value ?? string.Empty).Trim();
        return Labels.TryGetValue(raw.ToLowerInvariant(), out var label)
            ? (label, true, false) : (raw, false, raw.Length == 0);
    }

    public static IOrderedQueryable<TEntity> Apply<TEntity>(IQueryable<TEntity> query, string propertyName, bool descending, bool indicatorLabels = false)
        where TEntity : BaseEntity
    {
        var row = Expression.Parameter(typeof(TEntity), "row");
        var raw = Expression.Coalesce(Expression.Property(row, propertyName), Expression.Constant(""));
        var trimmed = Expression.Call(raw, nameof(string.Trim), Type.EmptyTypes);
        var normalized = Expression.Call(trimmed, nameof(string.ToLower), Type.EmptyTypes);
        // CriticidadIndicator conserva «Ninguna» y las variantes numéricas de su contrato actual.
        Expression label = indicatorLabels ? Expression.Constant("Media") : trimmed;
        Expression known = Expression.Constant(false);
        var labels = indicatorLabels ? IndicatorLabels : Labels;
        foreach (var (code, text) in labels)
        {
            var matches = Expression.Equal(normalized, Expression.Constant(code));
            known = Expression.OrElse(known, matches);
            label = Expression.Condition(matches, Expression.Constant(text), label);
        }
        var emptyKey = Expression.Lambda<Func<TEntity, bool>>(Expression.Equal(trimmed, Expression.Constant("")), row);
        var unknownKey = Expression.Lambda<Func<TEntity, bool>>(Expression.Not(known), row);
        var textKey = Expression.Lambda<Func<TEntity, string>>(label, row);
        var ordered = query.OrderBy(emptyKey);
        if (!indicatorLabels) ordered = ordered.ThenBy(unknownKey);
        return descending ? ordered.ThenByDescending(textKey).ThenBy(x => x.Id) : ordered.ThenBy(textKey).ThenBy(x => x.Id);
    }

    private static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        ["high"] = "Alta", ["alta"] = "Alta", ["alto"] = "Alta",
        ["low"] = "Baja", ["baja"] = "Baja", ["bajo"] = "Baja",
        ["medium"] = "Media", ["media"] = "Media", ["medio"] = "Media",
        ["critical"] = "Crítica", ["critica"] = "Crítica", ["crítica"] = "Crítica", ["critico"] = "Crítica", ["crítico"] = "Crítica",
        ["none"] = "Sin prioridad", ["ninguno"] = "Sin prioridad", ["ninguna"] = "Sin prioridad",
    };

    private static readonly IReadOnlyDictionary<string, string> IndicatorLabels =
        Labels.ToDictionary(x => x.Key, x => x.Value == "Sin prioridad" ? "Ninguna" : x.Value)
        .Concat(new Dictionary<string, string>
        {
            ["0"] = "Ninguna", ["1"] = "Baja", ["2"] = "Media", ["3"] = "Alta", ["4"] = "Crítica",
        }).ToDictionary(x => x.Key, x => x.Value);
}
