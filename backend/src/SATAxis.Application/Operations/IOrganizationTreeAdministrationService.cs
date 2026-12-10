namespace SATAxis.Application.Operations;

public interface IOrganizationTreeAdministrationService
{
    Task<UseCaseResponse> PreviewApprovalsAsync(Guid? id, OrganizationTreeNodeCommand command, Guid requester,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<long>> ApplyModelByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<PutOrganizationUnitRequest?> GetUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<OrganizationUnitAdministrationItem?> GetItemAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );
    Task<OrganizationUnitTablePage> GetTableAsync(SATAxis.Application.Common.PagedRequest request, CancellationToken cancellationToken = default);
    Task<SATAxis.Application.Common.PagedResult<OrganizationUnitOption>> GetOptionsAsync(string kind, int page, int pageSize,
        string? search, Guid? currentUnitId, Guid? selectedId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> CreateAsync(
        OrganizationTreeNodeCommand command,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateAsync(
        string type,
        Guid id,
        OrganizationTreeNodeCommand command,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteAsync(
        string type,
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );
}
