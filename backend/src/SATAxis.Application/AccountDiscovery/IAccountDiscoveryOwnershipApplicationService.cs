namespace SATAxis.Application.AccountDiscovery;

public interface IAccountDiscoveryOwnershipApplicationService
{
    Task ApplyOwnershipAsync(long taskId, CancellationToken cancellationToken = default);
}
