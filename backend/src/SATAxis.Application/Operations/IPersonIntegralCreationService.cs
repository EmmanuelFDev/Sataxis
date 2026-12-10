namespace SATAxis.Application.Operations;

public interface IPersonIntegralCreationService
{
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite aplicar altas gobernadas de Identidad.");

    Task<UseCaseResponse> PreviewLogicalAccountsAsync(CreateIntegralPersonRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite consultar Cuentas para el alta integral.");

    Task<UseCaseResponse> CreateAsync(
        CreateIntegralPersonRequest request,
        CancellationToken cancellationToken = default
    );
}
