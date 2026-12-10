namespace SATAxis.Application.Abstractions;

/// <summary>
/// Valida el contrato mínimo de base y permisos de una identidad runtime sin
/// intentar crear, alterar ni reparar objetos. El DDL pertenece exclusivamente
/// al proceso SATAxis.DbInstaller.
/// </summary>
public interface IRuntimeDatabaseReadinessService
{
    Task ValidateWorkerStartupAsync(
        CancellationToken cancellationToken = default
    );
    Task ValidateTestDataAsync(
        CancellationToken cancellationToken = default
    );
}
