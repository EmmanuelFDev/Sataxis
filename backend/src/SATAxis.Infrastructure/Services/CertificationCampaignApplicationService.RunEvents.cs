using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<PagedResult<CertificationRunEventView>?> GetRunEventsAsync(
        Guid runId, int page = 1, int pageSize = 100, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<PagedResult<CertificationRunEventView>?>(_db, async ct =>
        {
            var administrator = await CanReadAcrossCompaniesAsync(ct);
            var companyId = administrator ? null : await ResolveActorCompanyIdAsync(ct);
            if (!administrator && !companyId.HasValue) return null;
            // Autorizar por clave y Empresa. La línea de tiempo no necesita
            // materializar metadatos, evaluaciones ni resultados de Personas.
            var reference = await (from run in _db.CertificationCampaignRuns.AsNoTracking()
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                    on run.CertificationCampaignId equals campaign.Id
                where !run.IsDeleted && run.PublicId == runId
                    && (administrator || campaign.CompanyId == companyId)
                select new { run.Id, CampaignId = campaign.Id }).FirstOrDefaultAsync(ct);
            if (reference is null) return null;

            // El índice existente comienza por Campaña/Ejecución/OccurredAt.
            // La FK compuesta garantiza la pareja; ambos predicados permiten
            // buscar y recorrer ese índice sin cambiar el esquema.
            var source = _db.CertificationCampaignEvents.AsNoTracking()
                .Where(item => item.CertificationCampaignId == reference.CampaignId
                    && item.CertificationCampaignRunId == reference.Id);
            var total = await source.CountAsync(ct);
            var size = Math.Clamp(pageSize, 1, 100);
            var current = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
            using var budget = ReportReadBudget.Begin();
            var rows = await source.OrderBy(item => item.OccurredAt).ThenBy(item => item.Id)
                .Skip((current - 1) * size).Take(size)
                .Select(item => new { item.OccurredAt, item.Stage, item.Message }).ToListAsync(ct);
            return new PagedResult<CertificationRunEventView>(rows.Select(item => new CertificationRunEventView(
                item.OccurredAt, item.Stage, CertificationRunEventView.ResolveTitle(item.Stage), item.Message)).ToArray(),
                total, current, size);
        }, cancellationToken, _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);
}
