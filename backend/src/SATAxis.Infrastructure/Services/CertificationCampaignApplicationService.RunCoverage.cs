using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record CoverageQueryTables(string Population, string Platforms, string Discovery,
        string Groups, string Rows)
    {
        internal IEnumerable<string> All => [Rows, Groups, Discovery, Platforms, Population];
        internal static CoverageQueryTables Create()
        {
            var id = Guid.NewGuid().ToString("N");
            return new($"[#CoveragePeople_{id}]", $"[#CoveragePlatforms_{id}]",
                $"[#CoverageDiscovery_{id}]", $"[#CoverageGroups_{id}]", $"[#CoverageRows_{id}]");
        }
    }

    public Task<CertificationRunCoveragePage?> GetRunCoverageAsync(Guid runId,
        CertificationRunCoverageQuery query, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationRunCoveragePage?>(_db, async ct =>
        {
            var dimension = query.Dimension?.Trim().ToLowerInvariant();
            if (dimension is not ("platform" or "organization"))
                throw new ArgumentException("La dimensión de cobertura debe ser plataforma u organización.");
            var administrator = await CanReadAcrossCompaniesAsync(ct);
            var companyId = administrator ? null : await ResolveActorCompanyIdAsync(ct);
            if (!administrator && !companyId.HasValue) return null;
            var header = await (from run in _db.CertificationCampaignRuns.AsNoTracking()
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                    on run.CertificationCampaignId equals campaign.Id
                where !run.IsDeleted && run.PublicId == runId && (administrator || campaign.CompanyId == companyId)
                select new PersonRunHeader(run.Id, campaign.CompanyId, run.StartedAt)).FirstOrDefaultAsync(ct);
            if (header is null) return null;
            var people = PersonQueryTables.Create();
            var coverage = CoverageQueryTables.Create();
            try
            {
                await CreatePersonQueryTablesAsync(people, ct);
                await CreateCoverageQueryTablesAsync(coverage, ct);
                var historical = await PreparePersonContextsAsync(people, header, ct);
                await PreparePersonOutcomeGroupsAsync(people, header.Id, ct);
                await PreparePersonMetricRowsAsync(people, ct);
                await PrepareCoveragePopulationAsync(people, coverage, header, historical, ct);
                if (dimension == "platform") await PrepareCoveragePlatformsAsync(coverage, header.Id, ct);
                await PrepareCoverageOutcomeGroupsAsync(coverage, header.Id, dimension, ct);
                await PrepareCoverageRowsAsync(coverage, dimension, ct);
                return await ReadCoveragePageAsync(coverage, runId, query with { Dimension = dimension }, ct);
            }
            finally
            {
                foreach (var table in coverage.All)
                    try
                    {
                        await using var drop = PersonQueryCommand("DROP TABLE IF EXISTS " + table);
                        drop.CommandTimeout = 5;
                        await drop.ExecuteNonQueryAsync(CancellationToken.None);
                    }
                    catch (Exception error) when (error is DbException or InvalidOperationException)
                    { /* El rollback o cierre también retira las temporales; conservar el error original. */ }
                await DropPersonQueryTablesAsync(people);
            }
        }, cancellationToken,
            _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);

    private async Task CreateCoverageQueryTablesAsync(CoverageQueryTables tables, CancellationToken ct)
    {
        await using var command = PersonQueryCommand($"""
            CREATE TABLE {tables.Population}(Ordinal bigint NOT NULL,PersonId bigint NOT NULL,
                UnitId varchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,Label nvarchar(max) NOT NULL,Incomplete bit NOT NULL,
                INDEX IX_Person NONCLUSTERED(PersonId,Ordinal),INDEX IX_Unit NONCLUSTERED(UnitId));
            CREATE TABLE {tables.Platforms}(Ordinal bigint NOT NULL,PlatformId bigint NULL,
                GroupId varchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,Label nvarchar(max) NOT NULL);
            CREATE TABLE {tables.Discovery}(ItemId bigint NOT NULL PRIMARY KEY,PlatformId bigint NOT NULL,Label nvarchar(max) NOT NULL);
            CREATE TABLE {tables.Groups}(Ordinal bigint NOT NULL PRIMARY KEY,
                GroupId varchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,PersonId bigint NULL,InPopulation bit NOT NULL,
                ComparisonResult nvarchar(max) NULL,AccessKind nvarchar(max) NULL,Reason nvarchar(max) NULL,
                ReasonType int NOT NULL,Amount bigint NOT NULL,INDEX IX_Group NONCLUSTERED(GroupId,Ordinal));
            CREATE TABLE {tables.Rows}(Id varchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                Label nvarchar(max) NOT NULL,SearchText nvarchar(max) NOT NULL,Body nvarchar(max) NOT NULL,Matches bit NOT NULL,
                LabelOrder varbinary(max) NOT NULL,LabelTieOrder varbinary(max) NOT NULL,People int NOT NULL,CompletelyEvaluatedPeople int NOT NULL,
                CoverageIncompletePeople int NOT NULL,ApplicableAccesses int NOT NULL,EvaluatedAccesses int NOT NULL,
                AccessFindings int NOT NULL,AccountFindings int NOT NULL);
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<CertificationRunCoveragePage> ReadCoveragePageAsync(CoverageQueryTables tables,
        Guid runId, CertificationRunCoverageQuery query, CancellationToken ct)
    {
        var search = NormalizeCoverageSearch(query.Search ?? "");
        // La búsqueda se aplica al conjunto de coberturas, nunca a la página recibida.
        await using (var match = PersonQueryCommand($"""
            UPDATE {tables.Rows} SET Matches=CASE WHEN @search=N'' OR
                CHARINDEX(@search,SearchText COLLATE Latin1_General_100_BIN2)>0 THEN 1 ELSE 0 END;
            """, ("@search", search))) await match.ExecuteNonQueryAsync(ct);
        int total, unfiltered;
        await using (var count = PersonQueryCommand($"SELECT COUNT_BIG(*),COUNT_BIG(CASE WHEN Matches=1 THEN 1 END) FROM {tables.Rows};"))
        await using (var reader = await count.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            unfiltered = checked((int)reader.GetInt64(0)); total = checked((int)reader.GetInt64(1));
        }
        var size = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        var direction = query.SortDir?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
        var value = query.SortBy switch
        {
            "completelyEvaluatedPeople" => "CASE WHEN People=0 THEN -1 ELSE 1.0*CompletelyEvaluatedPeople/People END",
            "evaluatedAccesses" => "CASE WHEN ApplicableAccesses=0 THEN -1 ELSE 1.0*EvaluatedAccesses/ApplicableAccesses END",
            "accessFindings" => "AccessFindings",
            "accountFindings" => "AccountFindings",
            "" => "AccessFindings+AccountFindings",
            _ => "LabelOrder"
        };
        var order = query.SortBy == "" ? "AccessFindings+AccountFindings DESC,People DESC,LabelTieOrder,Id"
            : $"{value} {direction},LabelTieOrder,Id";
        var items = new List<CertificationRunCoverageRow>(size);
        using var budget = ReportReadBudget.Begin();
        await using (var command = PersonQueryCommand($"""
            SELECT Body FROM {tables.Rows} WHERE Matches=1 ORDER BY {order}
            OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """, ("@offset", (long)(page - 1) * size), ("@size", size)))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct)) items.Add(JsonSerializer.Deserialize<CertificationRunCoverageRow>(reader.GetString(0), PersonQueryJson)
                ?? throw new InvalidOperationException("No se pudo leer la cobertura de certificación."));
        return new(runId, query.Dimension, page, size, total, unfiltered, items);
    }

    private static string NormalizeCoverageSearch(string value)
        => new string(value.Normalize(System.Text.NormalizationForm.FormD)
            .Where(character => character is < '\u0300' or > '\u036f').ToArray()).ToLowerInvariant().Trim();
}
