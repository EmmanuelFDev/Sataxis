namespace SATAxis.Application.AccountDiscovery;

public interface IAccountDiscoveryReviewService
{
    Task<IReadOnlyList<AccountDiscoveryExecutionView>> ReadRunAsync(Guid runId, CancellationToken cancellationToken = default);
    Task<AccountDiscoveryRunTablePage> ReadRunTableAsync(Guid runId,AccountDiscoveryRunTableQuery query,CancellationToken cancellationToken=default);
    Task<AccountDiscoveryCoveragePage> ReadCoveragePageAsync(Guid executionId,int page,int pageSize,string sortBy="",string sortDir="asc",CancellationToken cancellationToken=default);
    Task<AccountDiscoveryObservationPage> ReadObservationsAsync(Guid executionId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<AccountOwnershipResolutionView> ResolveAsync(Guid observationId, ResolveAccountOwnershipRequest request, CancellationToken cancellationToken = default);
    Task<AccountDiscoveryExternalPreview> PreviewExternalAsync(Guid connectorId, Guid personId, CancellationToken cancellationToken = default);
    Task RequirePreviewRequesterAsync(long executionQueueItemId, CancellationToken cancellationToken);
}
