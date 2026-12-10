using SATAxis.Application.Operations;

namespace SATAxis.Application.Abstractions;

public interface IAccessDeviationQueryService
{
    Task<AccessDeviationPageResponse> GetPageAsync(AccessDeviationPageQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AccessDeviationRecipientAccountResponse>> GetRecipientAccountsAsync(Guid deviationId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AccessDeviationLogicalAccountCauseResponse>> GetRecipientCausesAsync(Guid deviationId, CancellationToken cancellationToken = default);
    Task<LogicalAccountRecipientUserOptions> GetRecipientUserOptionsAsync(string? search, int page, int pageSize,
        Guid? selectedUserId, CancellationToken cancellationToken = default);
}
