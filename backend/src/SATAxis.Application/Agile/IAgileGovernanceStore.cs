using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

/// <summary>
/// Puerto de persistencia especializado del modelo de organización ágil.
/// La capa HTTP usa identificadores de consulta/operación y nunca contiene SQL.
/// </summary>
public interface IAgileGovernanceStore
{
    Task EnsureSchemaAsync(
        CancellationToken cancellationToken = default
    );
    Task<AgileDashboardCounters> GetDashboardCountersAsync(
        CancellationToken cancellationToken = default
    );
    Task<IReadOnlyDictionary<string, object?>> GetCatalogAsync(
        CancellationToken cancellationToken = default
    );
    Task<IReadOnlyDictionary<string, object?>> GetLookupsAsync(
        CancellationToken cancellationToken = default
    );
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        AgileReadModel model,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken cancellationToken = default
    );
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
        long? personId,
        string? tribe,
        int pageSize,
        CancellationToken cancellationToken = default
    );
    Task ExecuteAsync(
        AgileCommand command,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default
    );
}
