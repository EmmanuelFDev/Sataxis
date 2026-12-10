using System.Text.Json;

using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public interface ITechnicalConnectionConsoleApplicationService
{
    Task ApplyModelChangeByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> UpdateAsync(Guid id, PutTechnicalConnectionRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PatchAsync(Guid id, JsonElement payload, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ReplaceCredentialsAsync(Guid id, ReplaceTechnicalConnectionCredentialsRequest request, CancellationToken cancellationToken = default);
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

}
