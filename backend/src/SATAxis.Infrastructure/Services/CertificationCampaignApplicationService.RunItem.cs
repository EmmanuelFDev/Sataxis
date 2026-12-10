using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationEvaluation?> GetRunItemAsync(Guid runId, Guid itemId,
        CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationEvaluation?>(_db, async ct =>
        {
            using var readBudget=ReportReadBudget.Begin();
            var administrator = await CanReadAcrossCompaniesAsync(ct);
            var companyId = administrator ? null : await ResolveActorCompanyIdAsync(ct);
            if (!administrator && !companyId.HasValue) return null;

            // Comprobar el alcance antes de leer los cuerpos históricos.
            var internalRunId = await (from run in _db.CertificationCampaignRuns.AsNoTracking()
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                    on run.CertificationCampaignId equals campaign.Id
                where !run.IsDeleted && run.PublicId == runId
                    && (administrator || campaign.CompanyId == companyId)
                select (long?)run.Id).FirstOrDefaultAsync(ct);
            if (!internalRunId.HasValue) return null;

            CertificationItem? item;
            using (var budget = ReportReadBudget.Begin())
                item = await _db.CertificationItems.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.CertificationCampaignRunId == internalRunId.Value
                        && row.PublicId == itemId, ct);
            if (item is null) return null;
            var accessible = _db.Database.IsSqlServer()
                ? await FindAccessibleSummaryRunAsync(runId, ct)
                : await FindAccessibleRunAsync(runId, ct);
            if (accessible is null) return null;
            var (runMetadata, campaignMetadata) = accessible.Value;

            var persons = await _db.Persons.AsNoTracking().Where(row => row.Id == item.PersonId)
                .Select(row => new Person { Id = row.Id, PublicId = row.PublicId, FirstName = row.FirstName,
                    LastName = row.LastName, EmployeeNumber = row.EmployeeNumber })
                .ToDictionaryAsync(row => row.Id, ct);
            var accounts = await _db.Accounts.AsNoTracking().Where(row => row.Id == item.AccountId)
                .Select(row => new Account { Id = row.Id, Username = row.Username })
                .ToDictionaryAsync(row => row.Id, ct);
            var platforms = await _db.TechnicalPlatforms.AsNoTracking().Where(row => row.Id == item.TechnicalPlatformId)
                .Select(row => new TechnicalPlatform { Id = row.Id, Code = row.Code, Name = row.Name })
                .ToDictionaryAsync(row => row.Id, ct);
            var applications = await _db.BusinessApplications.AsNoTracking().Where(row => row.Id == item.BusinessApplicationId)
                .Select(row => new BusinessApplication { Id = row.Id, Code = row.Code, Name = row.Name })
                .ToDictionaryAsync(row => row.Id, ct);

            IReadOnlyList<CertificationPersonResult> people = [];
            if (item.PersonId.HasValue)
            {
                // La selección interna también sirve si el catálogo actual ya no
                // contiene la Persona. El contexto congelado sigue siendo la fuente.
                people = _db.Database.IsSqlServer()
                    ? await ReadRunItemPersonContextsAsync(new(runMetadata.Id, campaignMetadata.CompanyId,
                        runMetadata.StartedAt), item.PersonId.Value, ct)
                    : (await BuildPersonResultsAsync(runMetadata, campaignMetadata.CompanyId, ct))
                        .Where(row => row.Person.PersonId == item.PersonId.Value).ToArray();
            }

            return CertificationRunItemViewProjector.Project(new CertificationRunItemProjectionSource
            {
                Run = runMetadata, Campaign = campaignMetadata, Items = [item],
                AccessDeviations = [], AccessRemediationTasks = [], Persons = persons, Accounts = accounts,
                TechnicalPlatforms = platforms, Applications = applications,
                Roles = new Dictionary<long, TechnicalRole>(), Permissions = new Dictionary<long, TechnicalPermission>(),
                TechnicalScopeApplications = CertificationHierarchySnapshotReader.ReadTechnicalApplications(runMetadata.ScopeSnapshotJson),
                PersonResults = people
            }).Evaluations.Single();
        }, cancellationToken, _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);

    private async Task<List<CertificationPersonResult>> ReadRunItemPersonContextsAsync(
        PersonRunHeader header, long personId, CancellationToken ct)
    {
        var tables = PersonQueryTables.Create();
        try
        {
            await CreatePersonQueryTablesAsync(tables, ct);
            var historical = await PreparePersonContextsAsync(tables, header, ct);
            // El presentador del ítem sólo necesita el contexto. No agrupar ni
            // recuperar las evidencias de las otras evaluaciones de la Persona.
            try { return await ReadPersonResultRowsAsync(tables, header.CompanyId, null, historical, ct, personId); }
            catch (JsonException) when (historical)
            {
                await using (var clear = PersonQueryCommand($"DELETE FROM {tables.Contexts};"))
                    await clear.ExecuteNonQueryAsync(ct);
                await PrepareFallbackPersonContextsAsync(tables, header, ct);
                return await ReadPersonResultRowsAsync(tables, header.CompanyId, null, false, ct, personId);
            }
        }
        finally { await DropPersonQueryTablesAsync(tables); }
    }
}
