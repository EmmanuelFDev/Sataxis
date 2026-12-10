using SATAxis.Domain.Common;

namespace SATAxis.Application.Persistence;

/// <summary>
/// Inicialización idempotente de la plataforma runtime: valida conexión y
/// esquema, y carga el catálogo técnico mínimo. No aplica DDL ni datos de prueba.
/// </summary>
public interface IPlatformInitializationService
{
    Task InitializeAsync(
        CancellationToken cancellationToken = default
    );
}
