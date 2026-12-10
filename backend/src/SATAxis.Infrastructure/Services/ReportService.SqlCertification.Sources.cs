using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record CertificationSourceInput(long RunId, int Ordinal, int Kind, string Json, bool InvalidArrayType, bool HasChildren);
    private sealed record CertificationSourceFact(long RunId, int Ordinal, Guid? ConnectorId, string? Name,
        bool LooseAvailable, bool StrictAvailable, bool LooseValid, bool StrictValid);

    private static async Task<(T Result, int Size)> CertificationWindowAsync<T>(int size, Func<int, Task<T>> readAndPrepare, int maximumSize = 100)
    {
        while (true)
        {
            using var budget = ReportReadBudget.Begin();
            try
            {
                var result = await readAndPrepare(size);
                return (result, budget.HasSpareCapacity ? Math.Min(maximumSize, size * 2) : size);
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1) { size = Math.Max(1, size / 2); }
        }
    }

    private async Task PrepareCertificationSourcesAsync(CertificationSqlState state, CancellationToken ct)
    {
        var facts = state.Table("SourceFacts"); var invalid = state.Table("InvalidSources");
        await using (var create = ProjectionCommand($"CREATE TABLE {facts}(RunId bigint NOT NULL,Ordinal int NOT NULL,ConnectorId uniqueidentifier NULL,Name nvarchar(max) NULL,"
            + "LooseAvailable bit NOT NULL,StrictAvailable bit NOT NULL,LooseValid bit NOT NULL,StrictValid bit NOT NULL,PRIMARY KEY(RunId,Ordinal));"
            + $"CREATE TABLE {invalid}(RunId bigint NOT NULL,Kind int NOT NULL,PRIMARY KEY(RunId,Kind));", new Dictionary<string, object?>()))
            await create.ExecuteNonQueryAsync(ct);
        try
        {
            long runCursor = -1; var ordinalCursor = -1; var size = 100;
            using var batch = new DataTable();
            batch.Columns.Add("RunId", typeof(long)); batch.Columns.Add("Ordinal", typeof(int)); batch.Columns.Add("ConnectorId", typeof(Guid)); batch.Columns.Add("Name", typeof(string));
            foreach (var column in new[] { "LooseAvailable", "StrictAvailable", "LooseValid", "StrictValid" }) batch.Columns.Add(column, typeof(bool));
            using var bulk = new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(), SqlBulkCopyOptions.Default,
                (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
            { DestinationTableName = facts, BatchSize = 100, EnableStreaming = true, BulkCopyTimeout = _db.Database.GetCommandTimeout() ?? 120 };
            foreach (DataColumn column in batch.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            while (true)
            {
                var (prepared, nextSize) = await CertificationWindowAsync(size, async take =>
                {
                    var input = new List<CertificationSourceInput>();
                    var sql = $"SELECT TOP(@take) s.RunId,s.Ordinal,s.SourceKind,s.MetaJson,"
                        + "CASE WHEN EXISTS(SELECT 1 FROM OPENJSON(CASE WHEN s.SourceKind=5 THEN s.RawJson ELSE N'{}' END) p "
                        + "WHERE p.[key] COLLATE Latin1_General_100_CI_AS IN(N'AbsenceAccountIds',N'ConfirmedAbsentAccounts') AND p.type NOT IN(0,4)) THEN 1 ELSE 0 END,"
                        + "CASE WHEN EXISTS(SELECT 1 FROM OPENJSON(CASE WHEN s.SourceKind=5 THEN s.RawJson ELSE N'{}' END) p "
                        + "CROSS APPLY OPENJSON(CASE WHEN p.type=4 THEN p.value ELSE N'[]' END) child "
                        + "WHERE p.[key] COLLATE Latin1_General_100_CI_AS IN(N'AbsenceAccountIds',N'ConfirmedAbsentAccounts')) THEN 1 ELSE 0 END "
                        + $"FROM {state.Table("Sources")} s WHERE s.RunId>@runCursor OR(s.RunId=@runCursor AND s.Ordinal>@ordinalCursor) ORDER BY s.RunId,s.Ordinal;";
                    await using (var command = ProjectionCommand(sql, new Dictionary<string, object?> { ["@take"] = take, ["@runCursor"] = runCursor, ["@ordinalCursor"] = ordinalCursor }))
                    await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
                        while (await reader.ReadAsync(ct)) input.Add(new(reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetInt32(4) != 0, reader.GetInt32(5) != 0));
                    var output = new List<CertificationSourceFact>(input.Count);
                    foreach (var source in input) output.Add(await PrepareCertificationSourceFactAsync(state, source, ct));
                    return output;
                });
                size = nextSize;
                if (prepared.Count == 0) break;
                foreach (var fact in prepared) batch.Rows.Add(fact.RunId, fact.Ordinal, (object?)fact.ConnectorId ?? DBNull.Value,
                    (object?)fact.Name ?? DBNull.Value, fact.LooseAvailable, fact.StrictAvailable, fact.LooseValid, fact.StrictValid);
                await bulk.WriteToServerAsync(batch, ct); batch.Clear();
                await using (var update = ProjectionCommand($"UPDATE s SET ConnectorId=f.ConnectorId,Name=f.Name,LooseAvailable=f.LooseAvailable,StrictAvailable=f.StrictAvailable "
                    + $"FROM {state.Table("Sources")} s JOIN {facts} f ON f.RunId=s.RunId AND f.Ordinal=s.Ordinal;"
                    + $"INSERT INTO {invalid}(RunId,Kind) SELECT DISTINCT f.RunId,k.Kind FROM {facts} f CROSS APPLY(VALUES(0,f.LooseValid),(1,f.StrictValid)) k(Kind,Valid) "
                    + $"WHERE k.Valid=0 AND NOT EXISTS(SELECT 1 FROM {invalid} i WHERE i.RunId=f.RunId AND i.Kind=k.Kind);DELETE FROM {facts};", new Dictionary<string, object?>()))
                    await update.ExecuteNonQueryAsync(ct);
                runCursor = prepared[^1].RunId; ordinalCursor = prepared[^1].Ordinal;
            }
            await using var invalidate = ProjectionCommand($"UPDATE s SET LooseAvailable=0 FROM {state.Table("Sources")} s WHERE EXISTS(SELECT 1 FROM {invalid} i WHERE i.RunId=s.RunId AND i.Kind=0);"
                + $"UPDATE s SET StrictAvailable=0 FROM {state.Table("Sources")} s WHERE EXISTS(SELECT 1 FROM {invalid} i WHERE i.RunId=s.RunId AND i.Kind=1);", new Dictionary<string, object?>());
            await invalidate.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            try
            {
                await using var drop = ProjectionCommand($"DROP TABLE IF EXISTS {facts};DROP TABLE IF EXISTS {invalid};", new Dictionary<string, object?>());
                drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* También pertenecen al rollback/cierre de la conexión del reporte. */ }
        }
    }

    private async Task<CertificationSourceFact> PrepareCertificationSourceFactAsync(CertificationSqlState state, CertificationSourceInput input, CancellationToken ct)
    {
        if (input.Kind == 0) throw new InvalidOperationException("La instantánea de fuentes de Certificación contiene un registro nulo.");
        if (input.Kind != 5) return new(input.RunId, input.Ordinal, null, null, false, false, false, false);
        using var document = JsonDocument.Parse(input.Json);
        var name = CertificationEvidenceSourceValue(document.RootElement, "ConnectorName") ?? CertificationEvidenceSourceValue(document.RootElement, "ConnectorCode");
        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (name is not null) ReportReadBudget.Current?.Charge(2L * name.Length);
        var looseValid = true; var looseAvailable = false; Guid? connectorId = null;
        try
        {
            var source = JsonSerializer.Deserialize<CertificationReportEvidenceSource>(input.Json, CertificationReportJsonOptions)!;
            if (source.Status is null) throw new InvalidOperationException("La instantánea de fuentes de Certificación contiene un estado nulo.");
            connectorId = source.ConnectorId;
            looseAvailable = source.ConnectorId != Guid.Empty && source.IsAvailable;
        }
        catch (JsonException) { looseValid = false; }
        var strictValid = !input.InvalidArrayType; var strictAvailable = false;
        try
        {
            var source = JsonSerializer.Deserialize<CertificationEvidenceSourceResult>(input.Json, CertificationReportJsonOptions)!;
            connectorId ??= source.ConnectorId;
            var proof = strictValid && input.HasChildren ? await ValidateCertificationSourceChildrenAsync(state, input.RunId, input.Ordinal, ct)
                : (Valid: strictValid, HasIds: false, HasProofs: false);
            strictValid &= proof.Valid;
            strictAvailable = strictValid && CertificationEvidenceSourceEvaluator.IsAvailable(source.Status, source.RunId, source.ErrorCount,
                source.RecordsRead, source.WarningCount, source.AbsenceEvidenceComplete,
                proof.HasIds || source.AbsenceAccountIds is { Count: > 0 }, proof.HasProofs || source.ConfirmedAbsentAccounts is { Count: > 0 });
        }
        catch (JsonException) { strictValid = false; }
        return new(input.RunId, input.Ordinal, connectorId, name, looseAvailable, strictAvailable, looseValid, strictValid);
    }

    private async Task<(bool Valid, bool HasIds, bool HasProofs)> ValidateCertificationSourceChildrenAsync(CertificationSqlState state,
        long runId, int ordinal, CancellationToken ct)
    {
        var sql = "SELECT CASE WHEN p.[key] COLLATE Latin1_General_100_CI_AS=N'AbsenceAccountIds' THEN 0 ELSE 1 END,CONVERT(int,child.type),child.value "
            + $"FROM {state.Table("Sources")} s CROSS APPLY OPENJSON(s.RawJson) p CROSS APPLY OPENJSON(CASE WHEN p.type=4 THEN p.value ELSE N'[]' END) child "
            + "WHERE s.RunId=@runId AND s.Ordinal=@ordinal AND p.[key] COLLATE Latin1_General_100_CI_AS IN(N'AbsenceAccountIds',N'ConfirmedAbsentAccounts');";
        await using var command = ProjectionCommand(sql, new Dictionary<string, object?> { ["@runId"] = runId, ["@ordinal"] = ordinal });
        await using var reader = await ReportReadBudget.ExecuteRowStreamAsync(command, ct);
        var hasIds = false; var hasProofs = false;
        while (await reader.ReadAsync(ct))
        {
            var kind = reader.GetInt32(0); var type = reader.GetInt32(1);
            var value = type == 0 ? "null" : type == 1 ? JsonSerializer.Serialize(reader.GetString(2)) : reader.GetString(2);
            try
            {
                if (kind == 0) { _ = JsonSerializer.Deserialize<long>(value, CertificationReportJsonOptions); hasIds = true; }
                else { _ = JsonSerializer.Deserialize<CertificationExternalAccountAbsence>(value, CertificationReportJsonOptions); hasProofs = true; }
            }
            catch (JsonException) { return (false, hasIds, hasProofs); }
        }
        return (true, hasIds, hasProofs);
    }
}
