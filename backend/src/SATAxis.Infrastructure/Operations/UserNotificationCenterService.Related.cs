using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class UserNotificationCenterService
{
    private async Task<IReadOnlyList<RelatedNotificationDto>> RelatedAsync(UserNotification row, CancellationToken ct)
    {
        // Sólo copias que el mismo destinatario ya puede consultar. No inferir relaciones por títulos.
        var resolutions = db.NotificationFollowUps.AsNoTracking()
            .Where(change => change.NotificationOccurrenceId == row.Occurrence.Id && change.EvidenceEventId.HasValue)
            .Select(change => change.EvidenceEventId!.Value);
        var previous = db.NotificationFollowUps.AsNoTracking()
            .Where(change => change.EvidenceEventId == row.Occurrence.PublicId).Select(change => change.NotificationOccurrenceId);
        var related = await (await AuthorizedAsync(row.RecipientSysUserId, ct)).AsNoTracking()
            .Where(other => other.Id != row.Id && (
                other.Occurrence.SourceType == row.Occurrence.SourceType && other.Occurrence.SourceId == row.Occurrence.SourceId
                || resolutions.Contains(other.Occurrence.PublicId) || previous.Contains(other.NotificationOccurrenceId)))
            .OrderByDescending(other => other.Occurrence.OccurredAt).ThenByDescending(other => other.Id)
            .Take(12).ToArrayAsync(ct);
        var facts = related.Select(other => other.Occurrence).DistinctBy(fact => fact.PublicId).ToArray();
        var states = await NotificationEventStateQuery.ReadAsync(db, facts, ct);
        var presentations = await NotificationProcessPresentationQuery.ReadAsync(db, facts, states, ct);
        return related.Select(other => new RelatedNotificationDto(other.PublicId,
                presentations.GetValueOrDefault(other.Occurrence.PublicId)?.CorrectedTitle ?? other.Occurrence.Title,
                other.Occurrence.Kind, other.Occurrence.OccurredAt))
            .OrderBy(other => other.OccurredAt).ThenBy(other => other.Id).ToArray();
    }
}
