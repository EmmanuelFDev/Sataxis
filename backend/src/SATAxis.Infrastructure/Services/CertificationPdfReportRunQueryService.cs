using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;

namespace SATAxis.Infrastructure.Services;

public sealed class CertificationPdfReportRunQueryService(SataxisDbContext db, DynamicEntityQueryOptions options,
    IEnumerable<IDynamicEntityReadScope<ReportRun>> scopes, ICurrentSysUserService actor,
    IExternalDirectoryAuthorizationReader? directory = null) : IDynamicEntityQueryService<ReportRun>
{
    public async Task<DynamicEntitySearchResult> SearchAsync(EntityGetManyDto request, CancellationToken cancellationToken = default)
        => await (await QueryAsync(cancellationToken)).SearchAsync(request, cancellationToken);
    public async Task<DynamicEntitySearchResult> SearchAsync<TQueryDto>(EntityGetManyDto request, CancellationToken cancellationToken = default)
        => await (await QueryAsync(cancellationToken)).SearchAsync<TQueryDto>(request, cancellationToken);
    public async Task<IReadOnlyDictionary<string, object?>> GetByIdAsync(string id, EntityGetSingleDto request, CancellationToken cancellationToken = default)
        => await (await QueryAsync(cancellationToken)).GetByIdAsync(id, request, cancellationToken);
    public async Task<IReadOnlyDictionary<string, object?>> GetByIdAsync<TQueryDto>(string id, EntityGetSingleDto request, CancellationToken cancellationToken = default)
        => await (await QueryAsync(cancellationToken)).GetByIdAsync<TQueryDto>(id, request, cancellationToken);
    private async Task<DynamicEntityQueryService<ReportRun>> QueryAsync(CancellationToken ct)
    {
        var allowed = await CertificationPdfReportAccess.FilterAsync(db.ReportRuns.AsNoTracking(), db, actor, ct, directory);
        return new(db, options, scopes.Append(new AuthorizedRuns(allowed)));
    }
    private sealed class AuthorizedRuns(IQueryable<ReportRun> allowed) : IDynamicEntityReadScope<ReportRun>
    {
        public IQueryable<ReportRun> Apply(IQueryable<ReportRun> query)
            => query.Where(row => allowed.Select(report => report.Id).Contains(row.Id));
    }
}
