namespace SATAxis.Application.Abstractions;

/// <summary>
/// Contrato neutral de persistencia para transportar evidencia segura de un
/// conflicto optimista sin filtrar dependencias de EF hacia API o Worker.
/// </summary>
public sealed record PersistenceConcurrencyDiagnostic(
    IReadOnlyList<PersistenceConcurrencyDiagnostic.Entry> Entries,
    string Phase = "Persistencia interna",
    bool? ExternalMutationStarted = null
)
{
    private const string ExceptionDataKey = "SATAxis.PersistenceConcurrencyDiagnostic";

    public sealed record Entry(
        string EntityType,
        string TableName,
        string EntityState,
        IReadOnlyDictionary<string, string> PrimaryKey,
        IReadOnlyDictionary<string, string> OriginalConcurrencyValues,
        IReadOnlyDictionary<string, string> CurrentConcurrencyValues,
        IReadOnlyDictionary<string, string> DatabaseConcurrencyValues,
        string DatabaseState
    );

    public static void Attach(
        Exception exception,
        PersistenceConcurrencyDiagnostic diagnostic
    )
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(diagnostic);
        exception.Data[ExceptionDataKey] = diagnostic;
    }

    public static bool TryRead(
        Exception exception,
        out PersistenceConcurrencyDiagnostic diagnostic
    )
    {
        ArgumentNullException.ThrowIfNull(exception);
        foreach (var current in Enumerate(exception))
        {
            if (current.Data[ExceptionDataKey] is PersistenceConcurrencyDiagnostic captured)
            {
                diagnostic = captured;
                return true;
            }
        }

        diagnostic = new PersistenceConcurrencyDiagnostic([]);
        return false;
    }

    private static IEnumerable<Exception> Enumerate(
        Exception exception
    )
    {
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Exception>();
        queue.Enqueue(exception);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.Flatten().InnerExceptions)
                {
                    queue.Enqueue(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                queue.Enqueue(current.InnerException);
            }
        }
    }
}
