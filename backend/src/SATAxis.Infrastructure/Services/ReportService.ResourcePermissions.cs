using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task RequireSourceReportPermissionAsync(string code, Guid? actorId, CancellationToken ct,
        bool export = false, IReadOnlyDictionary<string, string>? filters = null)
    {
        var required = ReportSourcePermissions.RequireFor(code, export);
        IReadOnlyList<string> grants = [];
        if (_reportActor?.SysUserPublicId is Guid currentActor && currentActor == actorId)
        {
            grants = await new ResourcePermissionEvaluator(_db, _reportActor).ReadCurrentAsync(ct);
        }
        else if (actorId is Guid publicId)
        {
            var requesterId = await _db.SysUsers.AsNoTracking().Where(user => user.PublicId == publicId && user.IsActive)
                .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);
            if (requesterId is long userId) grants = await ResourcePermissionEvaluator.ReadForRequesterAsync(_db, userId, ct);
        }
        var keys = grants.ToHashSet(StringComparer.Ordinal);
        if (!required.All(keys.Contains))
            throw new UnauthorizedAccessException("El usuario no tiene permiso para consultar o exportar esta fuente.");
        if (ReportSourcePermissions.IsCertificationResults(code) && !keys.Contains(CertificationCampaignPermissions.ReadRawCatalog))
            await RequireCertificationReportContextAsync(actorId!.Value, filters ?? new Dictionary<string, string>(), ct);
    }

    private async Task RequireCertificationReportContextAsync(Guid actorId, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        var campaignId = TryGuidFilter(filters, "campaignId", "certificationCampaignId");
        var runId = TryGuidFilter(filters, "runId", "certificationCampaignRunId", "run");
        if (!campaignId.HasValue && !runId.HasValue)
            throw new UnauthorizedAccessException("Abrí el reporte desde una campaña o ejecución de tu empresa.");
        var companyId = await (from user in _db.SysUsers.AsNoTracking()
            join person in _db.Persons.AsNoTracking() on user.PersonId equals person.Id
            where user.PublicId == actorId && user.IsActive && !person.IsDeleted
            select person.CompanyId).SingleOrDefaultAsync(ct);
        var campaigns = _db.CertificationCampaigns.AsNoTracking().Where(campaign => campaign.CompanyId == companyId
            && (!campaignId.HasValue || campaign.PublicId == campaignId));
        var allowed = companyId.HasValue && (runId.HasValue
            ? await _db.CertificationCampaignRuns.AsNoTracking().AnyAsync(run => run.PublicId == runId
                && campaigns.Any(campaign => campaign.Id == run.CertificationCampaignId), ct)
            : await campaigns.AnyAsync(ct));
        if (!allowed) throw new UnauthorizedAccessException("La campaña o ejecución no está disponible para tu usuario.");
    }

    internal static IReadOnlyList<string> ScheduledReportPermissions(ScheduledJob job)
    {
        if (!job.JobType.Equals("Report", StringComparison.OrdinalIgnoreCase)) return [];
        var code = string.IsNullOrWhiteSpace(job.Code) ? "CERTIFICATION_EXECUTIVE_SUMMARY" : job.Code;
        return ReportSourcePermissions.RequireFor(EffectiveReportCode(code, ParseReportFilters(job.ParametersJson)), export: true);
    }

    internal static bool CanConfigureScheduledReport(ScheduledJob job, IReadOnlySet<string>? grants)
    {
        if (grants is null) return true;
        try { return ScheduledReportPermissions(job).All(grants.Contains); }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        { return false; }
    }

    private async Task<bool> IsAuthorizedReportServiceExecutionAsync(CancellationToken ct) =>
        NotificationExecutionScope.ExecutionId is Guid executionId
        && await _db.ExecutionQueueItems.AsNoTracking().AnyAsync(item => item.PublicId == executionId
            && item.Status == ExecutionQueueStatuses.Running && item.JobType == ExecutionQueueTypes.ScheduledJob, ct);
}
