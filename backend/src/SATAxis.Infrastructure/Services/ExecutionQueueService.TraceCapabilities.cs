using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    public async Task<IReadOnlyDictionary<Guid, ExecutionQueueActionCapabilitiesDto?>> GetActionCapabilitiesAsync(
        IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count > MaximumBulkActionItems)
            throw new InvalidOperationException("La consulta de capacidades excede el tamaño permitido.");
        var rows = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ids.Contains(x.PublicId)).ToListAsync(cancellationToken);
        return (await ToOperationalDtosAsync(rows, cancellationToken)).ToDictionary(x => x.PublicId, x => x.ActionCapabilities);
    }
}
