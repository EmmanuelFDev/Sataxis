using Microsoft.Extensions.DependencyInjection;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

/// <summary>
/// Ejecuta una unidad poblacional con un alcance DI nuevo por intento. Un conflicto
/// optimista anterior a la plataforma recibe un único reintento con DbContext limpio.
/// </summary>
public sealed class PopulationPersonOperationExecutor(
    IServiceScopeFactory scopeFactory
)
{
    private const int MaximumAttempts = 2;
    private const string AttemptsDataKey = "SATAxis.PopulationPersonConcurrencyAttempts";

    public async Task<(T Result, IReadOnlyList<PersistenceConcurrencyDiagnostic> ConcurrencyConflicts)> ExecuteAsync<T>(
        Func<IServiceProvider, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operation);

        var diagnostics = new List<PersistenceConcurrencyDiagnostic>(MaximumAttempts);
        for (var attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var result = await operation(scope.ServiceProvider, cancellationToken);
                return (result, diagnostics);
            }
            catch (Exception exception)
            {
                if (!PersistenceConcurrencyDiagnostic.TryRead(exception, out var diagnostic))
                {
                    throw;
                }

                diagnostics.Add(diagnostic);
                if (attempt == MaximumAttempts)
                {
                    exception.Data[AttemptsDataKey] = diagnostics.ToArray();
                    throw;
                }
            }
        }

        throw new InvalidOperationException("No se pudo completar la unidad poblacional.");
    }

    public static IReadOnlyList<PersistenceConcurrencyDiagnostic> ReadConcurrencyAttempts(
        Exception exception
    )
    {
        ArgumentNullException.ThrowIfNull(exception);
        foreach (var current in Enumerate(exception))
        {
            if (current.Data[AttemptsDataKey] is IReadOnlyList<PersistenceConcurrencyDiagnostic> attempts)
            {
                return attempts;
            }
        }

        return PersistenceConcurrencyDiagnostic.TryRead(exception, out var diagnostic)
            ? [diagnostic]
            : Array.Empty<PersistenceConcurrencyDiagnostic>();
    }

    public static bool ContainsPersistenceConcurrencyDiagnostic(
        Exception exception
    )
    {
        return PersistenceConcurrencyDiagnostic.TryRead(exception, out _);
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
