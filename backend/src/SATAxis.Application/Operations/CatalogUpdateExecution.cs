using System.Data;
using SATAxis.Application.Persistence;

namespace SATAxis.Application.Operations;

/// <summary>Comparte la atomicidad de una petición, no sus DTOs ni las reglas de cada entidad.</summary>
public sealed class CatalogUpdateExecution(IApplicationDataSession dataSession) : ICatalogUpdateExecution
{
    public Task<TResult> ExecuteAsync<TResult>(Func<CancellationToken, Task<TResult>> update, CancellationToken cancellationToken = default)
        => dataSession.ExecuteTransactionAsync(update, cancellationToken, IsolationLevel.Serializable);
}
