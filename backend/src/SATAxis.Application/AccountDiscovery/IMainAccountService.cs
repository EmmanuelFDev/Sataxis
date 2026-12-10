using SATAxis.Application.Operations;

namespace SATAxis.Application.AccountDiscovery;

public interface IMainAccountService
{
    Task<MainAccountSource> ReadAsync(Guid personId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ChangeAsync(Guid personId, ChangeMainAccountRequest request, CancellationToken cancellationToken = default);
    Task ApplyAsync(long accountId, long executionQueueItemId, CancellationToken cancellationToken = default);
}
