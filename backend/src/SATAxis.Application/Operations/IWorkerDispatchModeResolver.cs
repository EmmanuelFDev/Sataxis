using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public interface IWorkerDispatchModeResolver
{
    Task<string> ResolveModeAsync(
        string group,
        CancellationToken cancellationToken = default
    );

}
