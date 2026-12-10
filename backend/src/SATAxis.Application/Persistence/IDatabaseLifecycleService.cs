using SATAxis.Domain.Common;

namespace SATAxis.Application.Persistence;

/// <summary>
/// Orquestación de ciclo de vida de la base. Encapsula la aplicación de la
/// migración consolidada, la recreación explícita y la comprobación del esquema.
/// </summary>
public interface IDatabaseLifecycleService
{
    Task<bool> CanConnectAsync(
        CancellationToken cancellationToken = default
    );
    Task EnsureSchemaAsync(
        CancellationToken cancellationToken = default
    );
    Task RecreateSchemaAsync(
        CancellationToken cancellationToken = default
    );
    Task<int> CountUserTablesAsync(
        CancellationToken cancellationToken = default
    );
}
