using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationPdfReportAccess
{
    public static async Task<IQueryable<ReportRun>> FilterAsync(
        IQueryable<ReportRun> reports, SataxisDbContext db, ICurrentSysUserService? actor, CancellationToken ct,
        IExternalDirectoryAuthorizationReader? directory = null, IReadOnlyCollection<string>? knownGrants = null)
    {
        reports = reports.Where(report => !ReportSourcePermissions.UnavailableReportCodes.Contains(report.ReportCode));
        if (actor?.SysUserPublicId is not Guid actorId)
            return reports.Where(report => !report.CertificationRunPublicId.HasValue);

        var grants = knownGrants ?? (actor is CertificationPdfRequester { SysUserId: long id }
            ? await ResourcePermissionEvaluator.ReadForRequesterAsync(db, id, ct)
            : await new ResourcePermissionEvaluator(db, actor).ReadCurrentAsync(ct));
        var keys = grants.ToHashSet(StringComparer.Ordinal);
        var allowedCodes = ReportSourcePermissions.ReadByCode
            .Where(source => source.Value.All(keys.Contains)
                && (!ReportSourcePermissions.IsAuditReport(source.Key) || keys.Contains(AuditLogPermissions.Export))
                && (!ReportSourcePermissions.IsCertificationResults(source.Key) || keys.Contains(CertificationCampaignPermissions.ReadRawCatalog)))
            .Select(source => source.Key).ToArray();
        reports = reports.Where(report => allowedCodes.Contains(report.ReportCode));

        if (!keys.Contains(CertificationCampaignRunPermissions.Read) || !keys.Contains(CertificationCampaignRunPermissions.ExportPdf))
            return reports.Where(report => !report.CertificationRunPublicId.HasValue);
        if (!keys.Contains(AccountPermissions.ReadDiscovery))
            reports = reports.Where(report => !report.CertificationRunPublicId.HasValue || !report.IncludesRestrictedSections);
        if (keys.Contains(CertificationCampaignPermissions.ReadAcrossCompanies)
            || !await reports.AnyAsync(report => report.CertificationRunPublicId.HasValue, ct)) return reports;
        var companyId = await (from user in db.SysUsers.AsNoTracking()
            join person in db.Persons.AsNoTracking() on user.PersonId equals person.Id
            where user.PublicId == actorId && user.IsActive && !user.IsDeleted && !person.IsDeleted
            select person.CompanyId).FirstOrDefaultAsync(ct);
        if (!companyId.HasValue) return reports.Where(report => !report.CertificationRunPublicId.HasValue);
        var runs = from run in db.CertificationCampaignRuns
            join campaign in db.CertificationCampaigns.IgnoreQueryFilters() on run.CertificationCampaignId equals campaign.Id
            where !run.IsDeleted && campaign.CompanyId == companyId
            select run.PublicId;
        return reports.Where(report => !report.IsDeleted && (!report.CertificationRunPublicId.HasValue
            || runs.Contains(report.CertificationRunPublicId.Value)));
    }
}
