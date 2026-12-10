using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorConsoleApplicationService
{
    public Task<UseCaseResponse> CreateAsync(JsonElement payload, CancellationToken cancellationToken = default)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            return await CreateCoreAsync(payload, ct);
        }, cancellationToken);
}
