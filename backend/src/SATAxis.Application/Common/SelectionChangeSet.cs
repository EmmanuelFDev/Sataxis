namespace SATAxis.Application.Common;

public sealed record SelectionChangeSet<T>(
    IReadOnlyList<T> Requested,
    IReadOnlyList<T> Added,
    IReadOnlyList<T> Removed,
    IReadOnlyList<T> Unchanged,
    IReadOnlyList<T> Duplicates
) where T : notnull;

public static class SelectionChangeSet
{
    public static SelectionChangeSet<T> Calculate<T>(
        IEnumerable<T> current,
        IEnumerable<T> requested,
        IEqualityComparer<T>? comparer = null
    ) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(requested);

        comparer ??= EqualityComparer<T>.Default;

        var currentItems = DistinctPreservingOrder(current, comparer);

        var requestedItems = new List<T>();
        var requestedSet = new HashSet<T>(comparer);
        var duplicateItems = new List<T>();
        var duplicateSet = new HashSet<T>(comparer);

        foreach (var item in requested)
        {
            if (requestedSet.Add(item))
            {
                requestedItems.Add(item);
                continue;
            }

            // Informar cada valor duplicado una sola vez.
            if (duplicateSet.Add(item))
            {
                duplicateItems.Add(item);
            }
        }

        var currentSet = new HashSet<T>(currentItems, comparer);

        var added = requestedItems
            .Where(item => !currentSet.Contains(item))
            .ToArray();

        var removed = currentItems
            .Where(item => !requestedSet.Contains(item))
            .ToArray();

        var unchanged = requestedItems
            .Where(currentSet.Contains)
            .ToArray();

        return new SelectionChangeSet<T>(
            Requested: requestedItems,
            Added: added,
            Removed: removed,
            Unchanged: unchanged,
            Duplicates: duplicateItems
        );
    }

    private static IReadOnlyList<T> DistinctPreservingOrder<T>(
        IEnumerable<T> source,
        IEqualityComparer<T> comparer
    ) where T : notnull
    {
        var result = new List<T>();
        var seen = new HashSet<T>(comparer);

        foreach (var item in source)
        {
            if (seen.Add(item))
            {
                result.Add(item);
            }
        }

        return result;
    }
}
