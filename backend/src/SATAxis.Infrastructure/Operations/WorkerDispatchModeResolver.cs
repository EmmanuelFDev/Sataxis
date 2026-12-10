using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class WorkerDispatchModeResolver : IWorkerDispatchModeResolver
{
    private readonly SataxisDbContext _db;

    public WorkerDispatchModeResolver(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<string> ResolveModeAsync(
        string group,
        CancellationToken cancellationToken = default
    )
    {
        var key = WorkerDispatchParameterKeys.ForGroup(group);
        var value = await _db.SystemParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(parameter => !parameter.IsDeleted && parameter.Key == key)
            .OrderByDescending(parameter => parameter.UpdatedAt ?? parameter.CreatedAt)
            .Select(parameter => parameter.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return WorkerDispatchModes.Configurable.Contains(value ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            ? WorkerDispatchModes.Configurable.First(mode => mode.Equals(value, StringComparison.OrdinalIgnoreCase))
            : WorkerDispatchModes.Manual;
    }
}
