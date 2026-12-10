using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationHierarchyOrphanAccountPage?> GetHierarchyOrphanAccountsAsync(Guid runId,
        int page = 1, int pageSize = 50, CancellationToken cancellationToken = default,
        string? sortBy = null, string? sortDir = null)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationHierarchyOrphanAccountPage?>(_db, async ct =>
        {
            var header = await FindReadRunHeaderAsync(runId, ct);
            if (header is null) return null;
            var contexts = PersonQueryTables.Create();
            var suffix = Guid.NewGuid().ToString("N");
            var facts = $"[#OrphanFacts_{suffix}]";
            var rows = $"[#OrphanRows_{suffix}]";
            try
            {
                // No hay Personas en estas filas. No descargar su población histórica
                // ni construir el árbol para consultar las Cuentas sin Persona.
                await CreatePersonQueryTablesAsync(contexts, ct);
                await CreateOrphanQueryTablesAsync(facts, rows, ct);
                var scope = await ReadRunTechnicalApplicationsAsync(header.Id, ct);
                var sources = await ReadOverviewEvidenceSourcesAsync(header.Id, ct);
                await WriteOrphanContributionsAsync(facts, header, contexts, scope, sources, ct);
                await ConsolidateOrphanRowsAsync(facts, rows, ct);
                return await ReadOrphanPageAsync(rows, runId, page, pageSize, sortBy, sortDir, ct);
            }
            finally
            {
                foreach (var table in new[] { rows, facts })
                    try
                    {
                        await using var drop = PersonQueryCommand("DROP TABLE IF EXISTS " + table);
                        drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
                    }
                    catch (Exception error) when (error is DbException or InvalidOperationException) { }
                await DropPersonQueryTablesAsync(contexts);
            }
        }, cancellationToken,
            _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);

    private async Task CreateOrphanQueryTablesAsync(string facts, string rows, CancellationToken ct)
    {
        await using var command = PersonQueryCommand($"""
            CREATE TABLE {facts}(Ordinal bigint NOT NULL PRIMARY KEY,GroupKey varbinary(max) NOT NULL,
                OutcomeKey varbinary(max) NOT NULL,Id varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                Platform nvarchar(max) NOT NULL,Application nvarchar(max) NOT NULL,Account nvarchar(max) NOT NULL,
                Finding bit NOT NULL,NotEvaluable bit NOT NULL,
                PlatformOrder varbinary(max) NOT NULL,ApplicationOrder varbinary(max) NOT NULL,AccountOrder varbinary(max) NOT NULL,
                PlatformSort varbinary(max) NOT NULL,ApplicationSort varbinary(max) NOT NULL,AccountSort varbinary(max) NOT NULL,
                PlatformMissing bit NOT NULL,ApplicationMissing bit NOT NULL,AccountMissing bit NOT NULL);
            CREATE TABLE {rows}(Id varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                Platform nvarchar(max) NOT NULL,Application nvarchar(max) NOT NULL,Account nvarchar(max) NOT NULL,
                State nvarchar(32) NOT NULL,Accesses int NOT NULL,Findings int NOT NULL,NotEvaluable int NOT NULL,
                PlatformOrder varbinary(max) NOT NULL,ApplicationOrder varbinary(max) NOT NULL,AccountOrder varbinary(max) NOT NULL,
                PlatformSort varbinary(max) NOT NULL,ApplicationSort varbinary(max) NOT NULL,AccountSort varbinary(max) NOT NULL,
                PlatformMissing bit NOT NULL,ApplicationMissing bit NOT NULL,AccountMissing bit NOT NULL,
                StateSort varbinary(max) NOT NULL);
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task ConsolidateOrphanRowsAsync(string facts, string rows, CancellationToken ct)
    {
        await using var command = PersonQueryCommand($"""
            WITH ranked AS(
                SELECT *,ROW_NUMBER() OVER(PARTITION BY GroupKey ORDER BY Ordinal) FirstLabel,
                    ROW_NUMBER() OVER(PARTITION BY GroupKey,OutcomeKey ORDER BY Ordinal DESC) LastOutcome FROM {facts}
            ), counts AS(
                SELECT GroupKey,CONVERT(int,COUNT_BIG(*)) Accesses,SUM(CONVERT(int,Finding)) Findings,
                    SUM(CONVERT(int,NotEvaluable)) NotEvaluable FROM ranked WHERE LastOutcome=1 GROUP BY GroupKey
            )
            INSERT INTO {rows}(Id,Platform,Application,Account,State,Accesses,Findings,NotEvaluable,
                PlatformOrder,ApplicationOrder,AccountOrder,PlatformSort,ApplicationSort,AccountSort,
                PlatformMissing,ApplicationMissing,AccountMissing,StateSort)
            SELECT f.Id,f.Platform,f.Application,f.Account,
                CASE WHEN c.NotEvaluable>0 THEN @incompleteState WHEN c.Findings>0 THEN @findingState ELSE @okState END,
                c.Accesses,c.Findings,c.NotEvaluable,f.PlatformOrder,f.ApplicationOrder,f.AccountOrder,
                f.PlatformSort,f.ApplicationSort,f.AccountSort,f.PlatformMissing,f.ApplicationMissing,f.AccountMissing,
                CASE WHEN c.NotEvaluable>0 THEN @error WHEN c.Findings>0 THEN @findings ELSE @ok END
            FROM ranked f JOIN counts c ON c.GroupKey=f.GroupKey WHERE f.FirstLabel=1;
            """, ("@error", OrphanTextKey("Error", true)), ("@findings", OrphanTextKey("Con desvíos", true)),
            ("@ok", OrphanTextKey("Sin desvíos", true)), ("@incompleteState", CertificationHierarchyPersonStates.CoverageIncomplete),
            ("@findingState", CertificationHierarchyPersonStates.Deviation), ("@okState", CertificationHierarchyPersonStates.Ok));
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<CertificationHierarchyOrphanAccountPage> ReadOrphanPageAsync(string rows, Guid runId,
        int page, int pageSize, string? sortBy, string? sortDir, CancellationToken ct)
    {
        int total;
        await using (var command = PersonQueryCommand($"SELECT COUNT_BIG(*) FROM {rows};"))
            total = checked((int)(long)(await command.ExecuteScalarAsync(ct))!);
        var size = Math.Clamp(pageSize, 1, 100);
        var current = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        var field = sortBy?.ToLowerInvariant() switch
        {
            "platform" => "Platform", "application" => "Application", "account" => "Account", "state" => "State", _ => ""
        };
        var direction = sortDir?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
        var missing = field is "Platform" or "Application" or "Account" ? field + "Missing," : "";
        var order = field.Length == 0 ? "PlatformOrder,ApplicationOrder,AccountOrder,Id" : $"{missing}{field}Sort {direction},Id";
        var items = new List<CertificationHierarchyOrphanAccountView>(size);
        using var budget = ReportReadBudget.Begin();
        await using var select = PersonQueryCommand($"""
            SELECT Id,Platform,Application,Account,State,Accesses,Findings,NotEvaluable FROM {rows}
            ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """, ("@offset", (long)(current - 1) * size), ("@size", size));
        await using var reader = await ReportReadBudget.ExecuteReaderAsync(select, ct);
        while (await reader.ReadAsync(ct)) items.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7)));
        return new(runId, current, size, total, items);
    }

    private static byte[] OrphanTextKey(string value, bool ignoreAccents)
        => CultureInfo.GetCultureInfo("es-AR").CompareInfo.GetSortKey(value,
            CompareOptions.IgnoreCase | (ignoreAccents ? CompareOptions.IgnoreNonSpace : CompareOptions.None)).KeyData;
}
