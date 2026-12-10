using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationRunIncidentPage?> GetRunIncidentsAsync(Guid runId, CertificationRunIncidentQuery query,
        CancellationToken cancellationToken = default)
        => WithRunIncidentRowsAsync(runId, (rows, _, ct) => ReadRunIncidentPageAsync(rows, runId, query, ct), cancellationToken);

    private Task<TResult?> WithRunIncidentRowsAsync<TResult>(Guid runId,
        Func<string, long, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken) where TResult : class
        => SataxisEfTransaction.ExecuteReadOnlyAsync<TResult?>(_db, async ct =>
        {
            var header = await FindReadRunHeaderAsync(runId, ct);
            if (header is null) return null;
            var sources = await ReadOverviewEvidenceSourcesAsync(header.Id, ct);
            var scope = await ReadRunTechnicalApplicationsAsync(header.Id, ct);
            var contexts = await PrepareRunContextLookupAsync(header, ct);
            IncidentReadTables? index = null;
            var rows = $"[#IncidentRows_{Guid.NewGuid():N}]";
            try
            {
                index = await PrepareIncidentReadIndexAsync(header.Id, sources, ct);
                await CreateRunIncidentRowsAsync(rows, ct);
                await PrepareRunIncidentRowsAsync(rows, index, header, contexts, sources, scope, ct);
                return await read(rows, header.Id, ct);
            }
            finally
            {
                try
                {
                    await using var drop = PersonQueryCommand("DROP TABLE IF EXISTS " + rows);
                    drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
                }
                catch (Exception error) when (error is DbException or InvalidOperationException)
                { /* Conservar el error original; el cierre o rollback también elimina la temporal. */ }
                if (index is not null) await DropIncidentReadIndexAsync(index);
                await DropPersonQueryTablesAsync(contexts);
            }
        }, cancellationToken,
            _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);

    private async Task CreateRunIncidentRowsAsync(string rows, CancellationToken ct,bool personRows=false)
    {
        await using var command = PersonQueryCommand($"""
            CREATE TABLE {rows}(Id varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                Body nvarchar(max) NOT NULL,Reason nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                SearchText nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PersonOrder varbinary(max) NOT NULL,TitleOrder varbinary(max) NOT NULL,ConnectorOrder varbinary(max) NOT NULL,
                Affected int NOT NULL,DefaultPerson varbinary(max) NOT NULL,DefaultConnector varbinary(max) NOT NULL,
                SubjectPerson bigint NULL,DefaultTitle varbinary(max) NOT NULL,
                CauseConnectorOrder varbinary(max) NOT NULL,CauseAccountOrder varbinary(max) NOT NULL,CauseIdOrder varbinary(max) NOT NULL
                {(personRows?",PersonSearch nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,Severity nvarchar(20) NOT NULL,PersonTitleOrder varbinary(max) NOT NULL,PersonAccountOrder varbinary(max) NOT NULL,PersonMessageOrder varbinary(max) NOT NULL":"")});
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<CertificationRunIncidentPage> ReadRunIncidentPageAsync(string rows, Guid runId,
        CertificationRunIncidentQuery query, CancellationToken ct)
    {
        var reason = query.Reason?.Trim() ?? "all";
        var access = query.AccessFilter?.Trim() ?? "all";
        if (access is not ("all" or "with-accesses" or "without-accesses"))
            throw new ArgumentException("El filtro de accesos de la incidencia no es válido.");
        var search = (query.Search ?? "").Trim().ToLower(CultureInfo.GetCultureInfo("es"));
        var predicate = "(@search=N'' OR CHARINDEX(@search,SearchText)>0)"
            + " AND (@reason=N'all' OR Reason=@reason AND DATALENGTH(Reason)=DATALENGTH(@reason))"
            + " AND (@access=N'all' OR @access=N'with-accesses' AND Affected>0 OR @access=N'without-accesses' AND Affected=0)";
        CertificationRunIncidentCounts counts; int total;
        await using (var command = PersonQueryCommand($"""
            SELECT COUNT_BIG(*),COUNT_BIG(CASE WHEN Affected>0 THEN 1 END),COUNT_BIG(CASE WHEN Affected=0 THEN 1 END),
                COUNT_BIG(CASE WHEN {predicate} THEN 1 END) FROM {rows};
            """, ("@search", search), ("@reason", reason), ("@access", access)))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            counts = new(checked((int)reader.GetInt64(0)), checked((int)reader.GetInt64(1)), checked((int)reader.GetInt64(2)));
            total = checked((int)reader.GetInt64(3));
        }
        var size = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        var field = query.SortBy?.ToLowerInvariant() switch
        { "person" => "PersonOrder", "connector" => "ConnectorOrder", "affected" => "Affected", "title" => "TitleOrder", _ => "" };
        var direction = query.SortDir?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
        var order = field.Length == 0 ? "DefaultPerson,DefaultConnector,Id" : $"{field} {direction},Id";
        var items = new List<CertificationRunIncidentSummary>(size);
        using var budget = ReportReadBudget.Begin();
        await using (var command = PersonQueryCommand($"""
            SELECT Body FROM {rows} WHERE {predicate} ORDER BY {order}
            OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """, ("@search", search), ("@reason", reason), ("@access", access), ("@offset", (long)(page - 1) * size), ("@size", size)))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct)) items.Add(JsonSerializer.Deserialize<CertificationRunIncidentSummary>(reader.GetString(0), PersonQueryJson)
                ?? throw new InvalidOperationException("No se pudo leer la incidencia de certificación."));
        return new(runId, page, size, total, counts, items);
    }
}
