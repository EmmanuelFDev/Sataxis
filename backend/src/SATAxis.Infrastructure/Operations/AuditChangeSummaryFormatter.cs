using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class AuditChangeSummaryFormatter
{
    internal static AuditChangeSummary? From(AuditLog log, TimeZoneInfo? timeZone = null)
    {
        var details = AuditChangeFormatter.Format(log, timeZone);
        return details.HasChanges ? new AuditChangeSummary(details.CompactSummary, details.FieldCount) : null;
    }

    internal static AuditChangeSummary? From(AuditChangePresentation presentation, TimeZoneInfo? timeZone = null)
    {
        var details = AuditChangeFormatter.Format(presentation, timeZone);
        return details.HasChanges ? new AuditChangeSummary(details.CompactSummary, details.FieldCount) : null;
    }
}
