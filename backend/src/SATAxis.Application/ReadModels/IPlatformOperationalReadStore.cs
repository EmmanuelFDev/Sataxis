namespace SATAxis.Application.ReadModels;

/// <summary>
/// Read models especializados para tablas operativas opcionales/legacy.
/// La API nunca conoce SQL ni conexiones; Infrastructure implementa estas
/// consultas con nombres y parámetros de negocio explícitos.
/// </summary>
public interface IPlatformOperationalReadStore
{
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
        long personId,
        string employeeNumber,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
        IReadOnlyCollection<long> personIds,
        IReadOnlyCollection<string> employeeNumbers,
        CancellationToken cancellationToken = default
    );

    Task<long> CountOptionalTableAsync(
        string logicalTable,
        CancellationToken cancellationToken = default
    );
}
