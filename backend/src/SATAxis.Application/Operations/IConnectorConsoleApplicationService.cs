using System.Text.Json;

using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IConnectorConsoleApplicationService
{
    Task ApplyModelChangeByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<object> GetOperationalListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    );
    Task<object?> GetOperationalDetailAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CreateAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    );

    object GetCatalog();
    Task<UseCaseResponse> UpdateAsync(Guid id, PutConnectorRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PatchAsync(Guid id, JsonElement payload, CancellationToken cancellationToken = default);
    Task<PagedResult<ConnectorRunPublicResponse>> GetRunsAsync(
        Guid id,
        PagedRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetFormatAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PreviewAsync(
        Guid id,
        JsonElement? payload,
        CancellationToken cancellationToken = default
    );

}
