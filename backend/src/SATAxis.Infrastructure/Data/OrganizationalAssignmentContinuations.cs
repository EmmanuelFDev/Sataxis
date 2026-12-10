using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Data;

/// <summary>Vincula autorizaciones del origen con su período de retorno, sin copiar ni reactivar Roles retirados.</summary>
internal static class OrganizationalAssignmentContinuations
{
    internal sealed record Reference(long Id, long OrganizationUnitPositionId, long? ContinuationOfAssignmentId);

    public static async Task<IReadOnlyDictionary<long, long>> ResolveAsync(SataxisDbContext db, long personId,
        IReadOnlyCollection<long> assignmentIds, CancellationToken ct)
    {
        var result = assignmentIds.Distinct().ToDictionary(x => x);
        if (result.Count == 0) return result;
        var rows = await db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PersonId == personId && !x.IsDeleted)
            .Select(x => new Reference(x.Id, x.OrganizationUnitPositionId, x.ContinuationOfAssignmentId))
            .ToDictionaryAsync(x => x.Id, ct);
        return Resolve(assignmentIds, rows);
    }

    internal static IReadOnlyDictionary<long, long> Resolve(IReadOnlyCollection<long> assignmentIds,
        IReadOnlyDictionary<long, Reference> rows)
    {
        var result = assignmentIds.Distinct().ToDictionary(x => x);
        foreach (var assignmentId in assignmentIds)
        {
            var visited = new HashSet<long>();
            var current = assignmentId;
            while (rows.TryGetValue(current, out var row) && row.ContinuationOfAssignmentId.HasValue)
            {
                if (!visited.Add(current)) throw new InvalidOperationException("La continuidad de la asignación contiene un ciclo.");
                var previous = row.ContinuationOfAssignmentId.Value;
                if (!rows.TryGetValue(previous, out var source) || source.OrganizationUnitPositionId != row.OrganizationUnitPositionId)
                    break;
                if (result.TryGetValue(previous, out var owner) && owner != assignmentId)
                    throw new InvalidOperationException("La autorización de origen corresponde a más de un período vigente.");
                result[previous] = assignmentId;
                current = previous;
            }
        }
        return result;
    }
}
