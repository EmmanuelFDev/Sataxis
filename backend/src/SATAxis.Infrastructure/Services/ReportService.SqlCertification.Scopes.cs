using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record CertificationScopeInput(long RunId, int Kind, int Ordinal, string Json);
    private sealed record CertificationScopeBatch(IReadOnlyList<CertificationScopeInput> Input,
        IReadOnlyList<object?[]> Contexts, IReadOnlyList<object?[]> Applications, IReadOnlySet<long> InvalidRuns);

    private async Task PrepareCertificationScopesAsync(CertificationSqlState state, CancellationToken ct)
    {
        var invalid = state.Table("InvalidScopes");
        await using (var create = ProjectionCommand($"CREATE TABLE {invalid}(Id bigint NOT NULL PRIMARY KEY);", new Dictionary<string, object?>()))
            await create.ExecuteNonQueryAsync(ct);
        try
        {
            var invalidSql = $"INSERT INTO {invalid}(Id) SELECT DISTINCT r.Id FROM {state.Table("Runs")} selected JOIN "
                + ReportSqlTable<CertificationCampaignRun>("r") + " ON r.Id=selected.Id CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.ScopeSnapshotJson)=1 THEN r.ScopeSnapshotJson ELSE N'{}' END) p "
                + "WHERE p.[key] COLLATE Latin1_General_100_CI_AS IN(N'PersonContexts',N'TechnicalScopeApplications') AND p.type<>4;";
            await using (var flag = ProjectionCommand(invalidSql, new Dictionary<string, object?>())) await flag.ExecuteNonQueryAsync(ct);
            using var contexts = new DataTable();
            contexts.Columns.Add("RunId", typeof(long)); contexts.Columns.Add("Ordinal", typeof(int)); contexts.Columns.Add("PersonId", typeof(long));
            foreach (var column in new[] { "PersonName", "EmployeeNumber", "Organizations", "PrimaryPosition", "Positions", "LaborRoles", "Hierarchies", "IdentityKey" }) contexts.Columns.Add(column, typeof(string));
            using var applications = new DataTable();
            applications.Columns.Add("RunId", typeof(long)); applications.Columns.Add("Ordinal", typeof(int)); applications.Columns.Add("ApplicationId", typeof(long)); applications.Columns.Add("PlatformId", typeof(long));
            foreach (var column in new[] { "ApplicationName", "PlatformName", "ConnectorIdsJson" }) applications.Columns.Add(column, typeof(string));
            using var contextBulk = CertificationBulkCopy(state.Table("Contexts"), contexts);
            using var appBulk = CertificationBulkCopy(state.Table("Applications"), applications);
            long runCursor = -1; var kindCursor = -1; var ordinalCursor = -1; var size = 100;
            while (true)
            {
                var (prepared, nextSize) = await CertificationWindowAsync(size, async take =>
                {
                    var input = new List<CertificationScopeInput>();
                    var sql = $"SELECT TOP(@take) s.RunId,s.Kind,s.Ordinal,s.RawJson FROM {state.Table("RawScopes")} s "
                        + "WHERE s.RunId>@runCursor OR(s.RunId=@runCursor AND(s.Kind>@kindCursor OR(s.Kind=@kindCursor AND s.Ordinal>@ordinalCursor))) ORDER BY s.RunId,s.Kind,s.Ordinal;";
                    await using (var command = ProjectionCommand(sql, new Dictionary<string, object?>
                    { ["@take"] = take, ["@runCursor"] = runCursor, ["@kindCursor"] = kindCursor, ["@ordinalCursor"] = ordinalCursor }))
                    await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
                        while (await reader.ReadAsync(ct)) input.Add(new(reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3)));
                    var contextRows = new List<object?[]>(); var appRows = new List<object?[]>(); var invalidRuns = new HashSet<long>();
                    foreach (var row in input)
                    {
                        try
                        {
                            object?[] rendered;
                            if (row.Kind == 0)
                            {
                                var person = JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(row.Json, CertificationReportJsonOptions)
                                    ?? throw new InvalidOperationException("El ámbito congelado de Certificación contiene una Persona nula.");
                                rendered = [row.RunId, row.Ordinal, person.PersonId, person.PersonName ?? "", person.EmployeeNumber ?? "",
                                    CertificationOrganizationPaths(person), CertificationPrimaryPositionName(person), CertificationPositionNames(person),
                                    CertificationLaborRoleNames(person), string.Join('\u001F', CertificationHierarchyPaths(person)),
                                    CertificationPersonIndicatorKey(new() { ["legajo"] = person.EmployeeNumber ?? "", ["persona"] = person.PersonName ?? "" })];
                                contextRows.Add(rendered);
                            }
                            else
                            {
                                var app = JsonSerializer.Deserialize<CertificationReportScopeApplication>(row.Json, CertificationReportJsonOptions)
                                    ?? throw new InvalidOperationException("El ámbito congelado de Certificación contiene una Aplicación nula.");
                                if (app.ConnectorIds is null) throw new InvalidOperationException("El ámbito congelado de Certificación contiene una lista de Conectores nula.");
                                rendered = [row.RunId, row.Ordinal, app.BusinessApplicationId, (object?)app.TechnicalPlatformId ?? DBNull.Value,
                                    app.ApplicationName ?? "", app.TechnicalPlatformName ?? "", JsonSerializer.Serialize(app.ConnectorIds)];
                                appRows.Add(rendered);
                            }
                            var characters = rendered.OfType<string>().Sum(value => (long)value.Length);
                            if (characters * 2 > ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                            ReportReadBudget.Current?.Charge(characters * 2);
                        }
                        catch (JsonException) { invalidRuns.Add(row.RunId); }
                    }
                    return new CertificationScopeBatch(input, contextRows, appRows, invalidRuns);
                });
                size = nextSize;
                if (prepared.Input.Count == 0) break;
                foreach (var row in prepared.Contexts) contexts.Rows.Add(row);
                foreach (var row in prepared.Applications) applications.Rows.Add(row);
                if (contexts.Rows.Count > 0) { await contextBulk.WriteToServerAsync(contexts, ct); contexts.Clear(); }
                if (applications.Rows.Count > 0) { await appBulk.WriteToServerAsync(applications, ct); applications.Clear(); }
                if (prepared.InvalidRuns.Count > 0)
                {
                    await using var flag = ProjectionCommand($"INSERT INTO {invalid}(Id) SELECT ids.Id FROM OPENJSON(@invalidRuns) WITH(Id bigint '$') ids WHERE NOT EXISTS(SELECT 1 FROM {invalid} i WHERE i.Id=ids.Id);",
                        new Dictionary<string, object?> { ["@invalidRuns"] = JsonSerializer.Serialize(prepared.InvalidRuns) });
                    await flag.ExecuteNonQueryAsync(ct);
                }
                var last = prepared.Input[^1]; runCursor = last.RunId; kindCursor = last.Kind; ordinalCursor = last.Ordinal;
            }
            var finalize = $"DELETE c FROM {state.Table("Contexts")} c WHERE EXISTS(SELECT 1 FROM {invalid} i WHERE i.Id=c.RunId);"
                + $"DELETE a FROM {state.Table("Applications")} a WHERE EXISTS(SELECT 1 FROM {invalid} i WHERE i.Id=a.RunId);"
                + $"UPDATE app SET Available=CASE WHEN EXISTS(SELECT 1 FROM OPENJSON(app.ConnectorIdsJson)) AND NOT EXISTS("
                + "SELECT 1 FROM OPENJSON(app.ConnectorIdsJson) connector WHERE NOT EXISTS(SELECT 1 FROM " + state.Table("Sources")
                + " source WHERE source.RunId=app.RunId AND source.ConnectorId=TRY_CONVERT(uniqueidentifier,connector.value) AND source.LooseAvailable=1)) THEN 1 ELSE 0 END FROM "
                + state.Table("Applications") + " app;";
            await using var finish = ProjectionCommand(finalize, new Dictionary<string, object?>());
            await finish.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            try
            {
                await using var drop = ProjectionCommand($"DROP TABLE IF EXISTS {invalid};", new Dictionary<string, object?>());
                drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* Pertenece también al cierre de la conexión del intento. */ }
        }
    }

    private SqlBulkCopy CertificationBulkCopy(string table, DataTable data)
    {
        var bulk = new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(), SqlBulkCopyOptions.Default,
            (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
        { DestinationTableName = table, EnableStreaming = true, BatchSize = 100, BulkCopyTimeout = _db.Database.GetCommandTimeout() ?? 120 };
        foreach (DataColumn column in data.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        return bulk;
    }
}
