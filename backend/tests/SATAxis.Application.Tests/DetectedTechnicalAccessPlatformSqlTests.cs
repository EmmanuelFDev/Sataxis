using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.DynamicQueries;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class DetectedTechnicalAccessPlatformSqlTests(ITestOutputHelper output)
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task PlatformCopyAndHistoricalRunJoinPreserveTheSameObservedAccessesAtVolume()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var platformIds = new List<Guid>();
        await using (var db = fixture.CreateContext())
        {
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.columns
                WHERE object_id = OBJECT_ID(N'sataxis.DetectedTechnicalAccess') AND name = N'TechnicalPlatformId'
                """).SingleAsync());
            for (var p = 0; p < 20; p++)
            {
                var platform = new TechnicalPlatform { Code = $"PLATAFORMA_{p}", Name = $"Plataforma {p}" };
                db.Add(platform);
                await db.SaveChangesAsync();
                platformIds.Add(platform.PublicId);
                var connections = Enumerable.Range(0, 2).Select(c => new TechnicalConnection
                {
                    Code = $"CONEXION_{p}_{c}", Name = $"Conexión {p} / {c}", Type = "SqlServer",
                    TechnicalPlatformId = platform.Id
                }).ToArray();
                db.AddRange(connections);
                await db.SaveChangesAsync();
                var connectors = connections.Select(c => new Connector
                {
                    Code = $"CONECTOR_{c.Code}", Name = $"Conector {c.Name}", TechnicalConnectionId = c.Id
                }).ToArray();
                db.AddRange(connectors);
                await db.SaveChangesAsync();
                var runCount = p == 0 ? 100 : p == 1 ? 60 : p < 6 ? 3 : 2;
                var runs = Enumerable.Range(0, runCount).Select(r => new ConnectorRun
                {
                    RunNumber = $"EJECUCION_{p}_{r}", ConnectorId = connectors[r % 2].Id,
                    TechnicalConnectionId = connections[r % 2].Id, TechnicalPlatformId = platform.Id
                }).ToArray();
                db.AddRange(runs);
                await db.SaveChangesAsync();
                db.AddRange(runs.Select(r => new DetectedTechnicalAccess
                {
                    ConnectorRunId = r.Id, TechnicalPlatformId = platform.Id,
                    ExternalTechnicalAccessId = "externo-0000", TechnicalAccessCode = "acceso-0000",
                    TechnicalAccessName = "Acceso 0000", Source = "SQLUnmapped",
                    RawJson = JsonSerializer.Serialize(new { detalle = new string('x', 256) })
                }));
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
            // Cada una de las 200 ejecuciones aporta 1.500 observaciones: 300.000 filas reales.
            // La inserción conserva las FK habilitadas y usa sólo los padres ya persistidos.
            await db.Database.ExecuteSqlRawAsync("""
                SELECT ConnectorRunId, TechnicalPlatformId, Source, RawJson
                INTO #origenes FROM sataxis.DetectedTechnicalAccess;
                WITH digito(n) AS (SELECT n FROM (VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) v(n)),
                numeros(n) AS (SELECT a.n + 10*b.n + 100*c.n + 1000*d.n
                    FROM digito a CROSS JOIN digito b CROSS JOIN digito c CROSS JOIN digito d)
                INSERT INTO sataxis.DetectedTechnicalAccess
                    (ConnectorRunId, TechnicalPlatformId, ExternalTechnicalAccessId, TechnicalAccessCode,
                     TechnicalAccessName, Source, RawJson, CreatedAt, IsDeleted)
                SELECT origen.ConnectorRunId, origen.TechnicalPlatformId,
                    CONCAT(N'externo-', RIGHT(CONCAT(N'0000', n.n), 4)),
                    CONCAT(N'acceso-', RIGHT(CONCAT(N'0000', n.n), 4)),
                    CONCAT(N'Acceso ', RIGHT(CONCAT(N'0000', n.n), 4)), origen.Source,
                    origen.RawJson, SYSUTCDATETIME(), 0
                FROM #origenes origen CROSS JOIN numeros n
                WHERE n.n BETWEEN 1 AND 1499 OPTION(MAXDOP 1);
                DROP TABLE #origenes;
                UPDATE STATISTICS sataxis.DetectedTechnicalAccess WITH FULLSCAN;
                UPDATE STATISTICS sataxis.ConnectorRun WITH FULLSCAN;
                UPDATE STATISTICS sataxis.TechnicalConnection WITH FULLSCAN;
                UPDATE STATISTICS sataxis.TechnicalPlatform WITH FULLSCAN;
                """);
        }

        await using var verify = fixture.CreateContext();
        Assert.Equal(300_000, await verify.DetectedTechnicalAccesses.CountAsync());
        Assert.Equal(0, await verify.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
            WHERE parent_object_id = OBJECT_ID(N'sataxis.DetectedTechnicalAccess')
              AND (is_disabled = 1 OR is_not_trusted = 1)
            """).SingleAsync());

        var service = new DynamicEntityQueryService<DetectedTechnicalAccess>(verify, new DynamicEntityQueryOptions(), []);
        foreach (var (position, expected) in new[] { (0, 150_000L), (1, 90_000L), (2, 4_500L), (19, 3_000L) })
        {
            var result = await service.SearchAsync<DetectedTechnicalAccessDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = ["externalTechnicalAccessId", "technicalPlatformId", "technicalAccessCode"],
                Filter = new QueryFilterGroupDto
                {
                    Filters = [new QueryFilterParamDto
                    {
                        Field = "technicalPlatformId", Operator = QueryFilterOperator.EQUAL,
                        Value = JsonSerializer.SerializeToElement(platformIds[position])
                    }]
                },
                Order = [new() { Field = "technicalAccessCode", Direction = QueryOrderDirection.ASC }],
                Pagination = new QueryPaginationDto { Page = 1, Size = 50 }, GetPaginationInfo = true
            });
            Assert.Equal(expected, result.PaginationInfo.RecordCount);
            Assert.Equal(50, result.Records.Count);
            Assert.All(result.Records, row => Assert.Equal(platformIds[position], row["technicalPlatformId"]));
        }

        var directory = Environment.GetEnvironmentVariable("SATAXIS_PLATFORM_BENCHMARK_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        await verify.Database.ExecuteSqlRawAsync("""
            ALTER INDEX ALL ON sataxis.DetectedTechnicalAccess REBUILD;
            UPDATE STATISTICS sataxis.DetectedTechnicalAccess WITH FULLSCAN;
            """);
        await using var connection = new SqlConnection(verify.Database.GetConnectionString());
        await connection.OpenAsync();
        output.WriteLine($"Servidor: {connection.ServerVersion}; observaciones: 300000; plataformas: 20; conexiones: 40; ejecuciones: 200.");
        foreach (var maximumParallelism in new[] { 0, 1 })
        foreach (var (scenario, platform, count, offset) in new[]
        {
            ("50porciento-conteo", 0, true, 0), ("50porciento-pagina", 0, false, 0),
            ("30porciento-conteo", 1, true, 0), ("30porciento-pagina", 1, false, 0),
            ("1porciento-conteo", 19, true, 0), ("1porciento-pagina", 19, false, 0),
            ("50porciento-pagina-profunda", 0, false, 100_000),
            ("certificacion-conteo", 0, true, 0), ("certificacion-pagina", 0, false, 0),
            ("ejecucion-pagina", 0, false, 0)
        })
        {
            var label = $"{(maximumParallelism == 1 ? "serial" : "normal")}-{scenario}";
            var copySql = QuerySql(false, count, offset, maximumParallelism, scenario);
            var joinSql = QuerySql(true, count, offset, maximumParallelism, scenario);
            // Calentamiento simétrico. No se vacían cachés del servidor compartido.
            await MeasureAsync(connection, copySql, platformIds[platform]);
            await MeasureAsync(connection, joinSql, platformIds[platform]);
            var copySamples = new List<Measurement>();
            var joinSamples = new List<Measurement>();
            for (var iteration = 0; iteration < 5; iteration++)
            {
                Measurement copy;
                Measurement join;
                if (iteration % 2 == 0)
                {
                    copy = await MeasureAsync(connection, copySql, platformIds[platform]);
                    join = await MeasureAsync(connection, joinSql, platformIds[platform]);
                }
                else
                {
                    join = await MeasureAsync(connection, joinSql, platformIds[platform]);
                    copy = await MeasureAsync(connection, copySql, platformIds[platform]);
                }
                Assert.Equal(copy.Rows, join.Rows);
                copySamples.Add(copy);
                joinSamples.Add(join);
            }
            Report(label, "copia", copySql, copySamples, directory);
            Report(label, "join", joinSql, joinSamples, directory);
        }
        output.WriteLine("Índices de DetectedTechnicalAccess (páginas de 8 KiB):");
        await using var sizes = connection.CreateCommand();
        sizes.CommandText = """
            SELECT i.name, SUM(s.used_page_count)
            FROM sys.indexes i JOIN sys.dm_db_partition_stats s ON s.object_id = i.object_id AND s.index_id = i.index_id
            WHERE i.object_id = OBJECT_ID(N'sataxis.DetectedTechnicalAccess') GROUP BY i.name ORDER BY i.name;
            """;
        await using (var reader = await sizes.ExecuteReaderAsync())
            while (await reader.ReadAsync()) output.WriteLine($"{reader.GetString(0)}: {reader.GetInt64(1)}");

    }

    private static string QuerySql(bool throughHistoricalRun, bool count, int offset, int maximumParallelism, string scenario)
    {
        var join = throughHistoricalRun
            ? "JOIN sataxis.ConnectorRun r ON r.Id = a.ConnectorRunId JOIN sataxis.TechnicalPlatform p ON p.Id = r.TechnicalPlatformId"
            : "JOIN sataxis.TechnicalPlatform p ON p.Id = a.TechnicalPlatformId";
        var select = count ? "COUNT_BIG(*)" : "a.Id, a.ExternalTechnicalAccessId, a.TechnicalAccessCode, a.TechnicalAccessName, a.Source, p.PublicId";
        var order = count ? "" : $"ORDER BY a.TechnicalAccessCode, a.Id OFFSET {offset} ROWS FETCH NEXT 50 ROWS ONLY";
        // El contexto procede de la ejecución fija aunque cambie la conexión actual.
        // OPTION(RECOMPILE) compara planes por selectividad sin sesgo por el primer parámetro.
        var parallelism = maximumParallelism == 1 ? ", MAXDOP 1" : "";
        var where = "a.IsDeleted = 0 AND p.IsDeleted = 0 AND p.PublicId = @platformId";
        if (scenario.StartsWith("certificacion", StringComparison.Ordinal))
        {
            // El panel incluye historia y filtra las ejecuciones de la evidencia y el alcance.
            where = "a.ConnectorRunId IN (SELECT Id FROM sataxis.ConnectorRun) AND a.TechnicalRoleId IS NULL AND a.TechnicalPermissionId IS NULL AND p.PublicId = @platformId";
            if (!count)
            {
                select = "a.*, p.PublicId";
                order = "ORDER BY a.Id OFFSET 0 ROWS FETCH NEXT 50 ROWS ONLY";
            }
        }
        else if (scenario == "ejecucion-pagina")
        {
            where += " AND a.ConnectorRunId = (SELECT MIN(Id) FROM sataxis.ConnectorRun)";
        }
        return $"SELECT {select} FROM sataxis.DetectedTechnicalAccess a {join} WHERE {where} {order} OPTION(RECOMPILE{parallelism});";
    }

    private static async Task<Measurement> MeasureAsync(SqlConnection connection, string sql, Guid platformId)
    {
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = "SET STATISTICS XML ON; " + sql + " SET STATISTICS XML OFF;";
        command.Parameters.Add("@platformId", SqlDbType.UniqueIdentifier).Value = platformId;
        var rows = new List<string>();
        var plan = "";
        var elapsed = Stopwatch.StartNew();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            do
            {
                while (await reader.ReadAsync())
                {
                    if (reader.FieldCount == 1 && reader.GetValue(0) is string xml && xml.Contains("<ShowPlanXML", StringComparison.Ordinal))
                        plan = xml;
                    else
                        rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i =>
                            Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
                }
            } while (await reader.NextResultAsync());
        }
        elapsed.Stop();
        Assert.False(string.IsNullOrWhiteSpace(plan), "SQL Server debe devolver el plan real de la consulta.");
        var document = XDocument.Parse(plan);
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        var time = document.Descendants(ns + "QueryTimeStats").Single();
        var reads = document.Descendants(ns + "RunTimeCountersPerThread")
            .Sum(x => (long?)x.Attribute("ActualLogicalReads") ?? 0);
        return new Measurement(rows, (long)time.Attribute("CpuTime")!, (long)time.Attribute("ElapsedTime")!,
            reads, elapsed.Elapsed.TotalMilliseconds, plan);
    }

    private void Report(string label, string variant, string sql, List<Measurement> samples, string? directory)
    {
        var cpu = samples.Select(x => x.CpuMs).Order().ElementAt(2);
        var elapsed = samples.Select(x => x.ElapsedMs).Order().ElementAt(2);
        var reads = samples.Select(x => x.LogicalReads).Order().ElementAt(2);
        var wall = samples.Select(x => x.WallMs).Order().ElementAt(2);
        output.WriteLine($"{label}; {variant}; CPU(ms)={cpu}; SQL(ms)={elapsed}; lecturas={reads}; cliente(ms)={wall:F1}");
        if (string.IsNullOrWhiteSpace(directory)) return;
        File.WriteAllText(Path.Combine(directory, $"{label}-{variant}.sql"), sql);
        File.WriteAllText(Path.Combine(directory, $"{label}-{variant}.sqlplan"), samples[2].Plan);
        File.WriteAllText(Path.Combine(directory, $"{label}-{variant}.json"), JsonSerializer.Serialize(samples.Select(x =>
            new { x.CpuMs, x.ElapsedMs, x.LogicalReads, x.WallMs }), new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed record Measurement(List<string> Rows, long CpuMs, long ElapsedMs, long LogicalReads, double WallMs, string Plan);
}
