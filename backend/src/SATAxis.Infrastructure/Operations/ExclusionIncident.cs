using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ExclusionIncident
{
    internal static async Task<IReadOnlyList<string>> RefreshAsync(SataxisDbContext db, long personId,
        EffectiveAccessCalculation calculation, CancellationToken ct)
    {
        var prefix = $"EXC-{personId}-";
        var prior = await db.AccessDeviations.AsTracking().Where(x => !x.IsDeleted && x.PersonId == personId
            && x.DeviationType == AccessDeviationTypes.ManualReviewRequired && x.DeviationNumber.StartsWith(prefix)).ToListAsync(ct);
        var problems = calculation.Roles.Any(r => r.ExpectedOrigins.Any(o => o.ExcludedPermissions is { Count: > 0 }))
            ? (await ExclusionImpact.ResolveAsync(db, calculation, ct)).Blocked : new Dictionary<long, string>();
        var now = DateTimeOffset.UtcNow;
        var messages = new List<string>();
        foreach (var (permission, parent) in problems)
        {
            var message = $"El rol físico {parent} incluye un permiso excluido. Se bloqueó su concesión sin retirar el rol existente.";
            messages.Add(message);
            var number = prefix + permission;
            var item = prior.SingleOrDefault(x => x.DeviationNumber == number);
            if (item is null)
            {
                item = new AccessDeviation { DeviationNumber = number, PersonId = personId, TechnicalPermissionId = permission,
                    DeviationType = AccessDeviationTypes.ManualReviewRequired, Severity = "High", SourceDetectedAt = now };
                db.AccessDeviations.Add(item);
            }
            if (item.Status == AccessDeviationStatuses.Closed)
            {
                item.Status = AccessDeviationStatuses.Open;
                item.ResolutionNotes = "";
                item.SourceDetectedAt = now;
            }
            item.Description = message;
            item.RecommendedAction = "Revisar la composición física y las exclusiones de la Identidad.";
        }
        foreach (var item in prior.Where(x => x.Status != AccessDeviationStatuses.Closed
            && x.TechnicalPermissionId is long id && !problems.ContainsKey(id)))
        {
            item.Status = AccessDeviationStatuses.Closed;
            item.SourceEvidenceAt = now;
            item.ResolutionNotes = "La nueva evaluación de los orígenes efectivos ya no presenta la incompatibilidad.";
        }
        return messages;
    }
}
