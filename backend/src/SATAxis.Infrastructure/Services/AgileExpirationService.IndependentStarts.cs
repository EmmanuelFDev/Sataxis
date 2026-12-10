using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    private async Task<IReadOnlyList<ActivationCandidate>> ReadIndependentStartsAsync(
        IReadOnlyList<ActivationCandidate> candidates, CancellationToken ct)
    {
        // La creación o activación aplicada después del inicio ya reconcilia ese cambio.
        // Un inicio natural sólo existe si la definición estaba vigente antes de su fecha.
        var eligible = candidates.Where(x => x.ActivationAt >= x.SourceCreatedAt).ToArray();
        if (eligible.Length == 0) return eligible;
        var ids = eligible.Select(x => x.SourceId).Distinct().ToArray();
        var firstBoundary = eligible.Min(x => x.ActivationAt);
        var applied = await _db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(x => !x.IsDeleted && ids.Contains(x.EntityId) && SourceTypes.Contains(x.EntityType)
                && x.AppliedAt >= firstBoundary && x.RevertedAt == null)
            .Select(x => new { x.EntityType, x.EntityId, x.AppliedAt, x.BeforeJson, x.AfterJson })
            .ToArrayAsync(ct);
        return eligible.Where(candidate => !applied.Any(snapshot => snapshot.EntityType == candidate.SourceType
            && snapshot.EntityId == candidate.SourceId && snapshot.AppliedAt >= candidate.ActivationAt
            && TemporalValidityAuthorization.TryStart(snapshot.AfterJson, out var after) && after == candidate.ActivationAt
            && (!TemporalValidityAuthorization.TryStart(snapshot.BeforeJson, out var before) || before != after
                || BecomesActive(snapshot.BeforeJson, snapshot.AfterJson)))).ToArray();
    }
}
