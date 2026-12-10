using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class UserNotificationCenterService
{
    private async Task<NotificationDetailDto> OrganizationalNoticeDetailAsync(UserNotification row,
        IReadOnlyCollection<SysRole> roles, CancellationToken ct)
    {
        var source = row.Occurrence;
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(item => item.PublicId == source.SourceId, ct);
        var captured = task is null ? null : await OrganizationalNoticeMetadata.ReadAppliedAsync(db, task, ct);
        var summary = NotificationEventSummaryQuery.OrganizationalSummary(source, task, captured);
        var states = await NotificationEventStateQuery.ReadAsync(db, [source], ct);
        var notice = Map(row, summary) with { State = states[source.PublicId] };
        var fullAccess = NotificationAccessPolicy.CanView(roles, "access-change-tasks");
        var fullContext = fullAccess && task is not null
            ? await NotificationContextQuery.ForExecutionAsync(db, task, source.Reference, ct, includeTaskActors: true) : null;
        if (fullContext is not null) fullContext = NotificationEventSummaryQuery.EnrichContext(fullContext, summary);
        // No consultar recursos, cambios, Motivo o actores privados para la proyección básica.
        return new NotificationDetailDto(notice, null, [], fullContext, source.Reference, [])
        {
            CanOpenOrigin = fullAccess && task is { IsDeleted: false }
        };
    }
}
