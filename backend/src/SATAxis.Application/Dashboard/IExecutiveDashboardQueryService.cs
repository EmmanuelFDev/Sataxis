namespace SATAxis.Application.Dashboard;

/// <summary>
/// Caso de uso de lectura del tablero ejecutivo. La capa HTTP no conoce
/// persistencia ni reglas de agregación.
/// </summary>
public interface IExecutiveDashboardQueryService
{
    Task<object> GetAsync(
        string? range,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken = default
    );
}
