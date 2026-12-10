namespace SATAxis.Application.Operations;

public interface IOrganizationTreeApplicationService
{
    Task<UseCaseResponse> TreeAsync(
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DetailAsync(
        string? sourceType,
        Guid? id,
        string? tab,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> LookupsAsync(
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CreateNodeAsync(
        OrganizationNodeCommand request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateNodeAsync(
        OrganizationNodeCommand request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteNodeAsync(
        string type,
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );
}
