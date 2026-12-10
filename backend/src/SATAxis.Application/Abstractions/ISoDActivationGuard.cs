namespace SATAxis.Application.Abstractions;

/// <summary>
/// Ejecuta una activación y valida, dentro de la misma transacción, que el nuevo
/// acceso esperado no introduzca un conflicto de segregación de funciones.
/// </summary>
public interface ISoDActivationGuard
{
    Task<TResult> ExecuteAsync<TResult>(
        long internalExecutionQueueItemId,
        Func<CancellationToken, Task<TResult>> applyActivation,
        CancellationToken cancellationToken = default);

    Task EnsureAccountActivationAllowedAsync(
        long internalPersonId,
        long internalAccountId,
        IReadOnlyCollection<long> internalTechnicalRoleIds,
        IReadOnlyCollection<long> internalTechnicalPermissionIds,
        CancellationToken cancellationToken = default);
}
