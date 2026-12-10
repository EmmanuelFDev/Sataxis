using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AuditAndSoDSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LoadAuditPrefilterKeepsOrdinalSelectionAndDoesNotTransferIrrelevantMessages()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var instant = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        (string Action, string Message, string Module, string Category)[] values =
        [
            ("IMPORTED", "", "", ""), ("Read", "connecTOR resultado", "", ""),
            ("Read", "", "MaTrIZ", ""), ("Read", "", "", "SEED"),
            ("Read", "Carga completada", "", ""), ("Read", "MATRIX resultado", "", ""),
            ("car", "ga", "", ""), ("mat", "", "", "rix"),
            ("Read", "İMPORT", "", ""), ("Read", "impórt", "", ""),
            ("Read", "ımport", "", ""), ("Read", "MATRıX", "", ""),
            ("Read", "maŤrix", "", ""), ("Read", "ſeed", "", ""),
            ("Read", "", "", ""), ("Read", "ma\0trix", "", "")
        ];
        var logs = values.Select((value, index) => new AuditLog
        {
            Action = value.Action, Message = value.Message, Module = value.Module, Category = value.Category,
            EventCode = "PREFILTER-" + index.ToString("D2"), Timestamp = instant.AddSeconds(index), Result = "Success"
        }).ToArray();
        db.AddRange(logs);
        var irrelevantMessage = new string('x', 1024);
        db.AddRange(Enumerable.Range(0, 2000).Select(index => new AuditLog { Action = "Read", Message = irrelevantMessage,
            Module = "Otro", Category = "Consulta", Timestamp = instant, EventCode = "IRRELEVANT-" + index, Result = "Success" }));
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var words = new[] { "seed", "import", "carga", "connector", "matriz", "matrix" };
        var expected = logs.Where(log => words.Any(word => (log.Action + " " + log.Message + " " + log.Module + " " + log.Category)
            .Contains(word, StringComparison.OrdinalIgnoreCase))).OrderBy(log => log.EventCode, StringComparer.Ordinal).ToArray();
        await db.Database.OpenConnectionAsync();
        var connection = (Microsoft.Data.SqlClient.SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled = true; connection.ResetStatistics();
        var page = await new ReportService(db).QueryAsync(new("LOAD_EVENTS", FiltersJson:
            """{"selectedColumns":"codigo,mensaje","sortBy":"codigo","sortDir":"asc"}""", PageSize: 100));
        Assert.Equal(expected.Length, page.Total);
        Assert.Equal(expected.Select(log => log.EventCode), page.Items.Select(row => row["codigo"]));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 3_000_000,
            "La auditoría ajena a cargas debe quedar fuera de las ventanas transferidas.");
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LoadEventsKeepConnectorRunFieldsWithoutReadingItsLargeConfiguration()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "LOAD-PL", Name = "Plataforma sintética" };
        db.AddRange(platform, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "LOAD-CONN", Name = "Conexión sin ejecución",
            Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "LOAD-CTR", Name = "Conector histórico", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"dato_sin_uso\":\"" + new string('x', 2_100_000) + "\"}" };
        db.Add(connector); await db.SaveChangesAsync();
        db.Add(new ConnectorRun { RunNumber = "LOAD-RUN", ConnectorId = connector.Id, TechnicalConnectionId = connection.Id,
            TechnicalPlatformId = platform.Id, Status = ConnectorRunStatuses.CompletedWithWarnings,
            TriggeredBy = "operador", RecordsRead = 10, RecordsNormalized = 8, ErrorCount = 2, WarningCount = 3,
            Summary = "Lectura sintética ya terminada" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var page = await new ReportService(db).QueryAsync(new("LOAD_EVENTS", FiltersJson:
            """{"selectedColumns":"codigo,conector,accion,filas_totales,filas_validas,filas_error,advertencias,mensaje,usuario"}"""));
        var row = Assert.Single(page.Items);
        Assert.Equal("LOAD-RUN", row["codigo"]); Assert.Equal("Conector histórico", row["conector"]);
        Assert.Equal("Lectura de conector", row["accion"]); Assert.Equal("10", row["filas_totales"]);
        Assert.Equal("8", row["filas_validas"]); Assert.Equal("2", row["filas_error"]);
        Assert.Equal("3", row["advertencias"]); Assert.Equal("operador", row["usuario"]);
        Assert.Equal("Lectura sintética ya terminada", row["mensaje"]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LoadEventsDoNotReadUnselectedLargeAuditPayloadsAndExportEveryRow()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var owner = new SysUser { Username = "carga-user", Email = "carga-user@example.test", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador de prueba", IsActive = true };
        db.AddRange(owner, role, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = owner.Id, SysRoleId = role.Id });
        var payload = "{\"dato_sin_uso\":\"" + new string('x', 131_072) + "\"}";
        Assert.True((long)payload.Length * 100 * sizeof(char) > 16 * 1024 * 1024);
        var instant = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        for (var index = 0; index < 103; index++)
            db.Add(new AuditLog { Username = owner.Username, SysUserPublicId = owner.PublicId, Timestamp = instant.AddSeconds(index), Action = "ImportCompleted",
                Message = $"Importación {index:D3}", Result = "Success", EventCode = $"WIDE-{index:D3}", OldValuesJson = payload });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var basePath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "sataxis-load-wide-report"));
        var root = Path.Combine(basePath, Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store);
            const string filters = """{"selectedColumns":"codigo,mensaje","sortBy":"codigo","sortDir":"asc"}""";
            var page = await service.QueryAsync(new("LOAD_EVENTS", FiltersJson: filters, Page: 99999, PageSize: 25));
            Assert.Equal(103, page.Total); Assert.Equal(5, page.Page); Assert.Equal(3, page.Items.Count);
            Assert.Equal("WIDE-100", page.Items[0]["codigo"]); Assert.Equal("Importación 102", page.Items[^1]["mensaje"]);
            Assert.Equal("103", page.Kpis["Completados"]);
            var queueId = Guid.NewGuid();
            var run = new ReportRun { RunNumber = "WIDE-LOAD", ReportCode = "LOAD_EVENTS", Format = "CSV",
                FiltersJson = filters, ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = queueId,
                ExportRequestedBySysUserPublicId = owner.PublicId };
            db.Add(run); await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.GenerateExportAsync(run.PublicId, queueId, _ => Task.CompletedTask));
            Assert.Equal("Failed", run.Status);
            Assert.Empty(run.Content);
        }
        finally
        {
            var resolved = Path.GetFullPath(root);
            Assert.StartsWith(basePath + Path.DirectorySeparatorChar, resolved, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AuditSummaryCountsDistinctHistoricalActorsWithinTheFilteredScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "AUD-SUM", FirstName = "Ana", LastName = "Pérez", Email = "ana@audit.example.test" };
        db.AddRange(person, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var assigned = new SysUser { Username = "actual", Email = person.Email, PersonId = person.Id };
        var unassigned = new SysUser { Username = "sinpersona", Email = "sinpersona@audit.example.test", DisplayName = "Alias que no debe aparecer" };
        db.AddRange(assigned, unassigned); await db.SaveChangesAsync();
        var missing = Guid.NewGuid();
        (string Name, Guid? Id)[] actors = [
            ("anterior", assigned.PublicId), ("anterior", assigned.PublicId), ("ANTERIOR", assigned.PublicId),
            ("", assigned.PublicId), ("actual", null), ("", missing), ("externo", missing),
            ("sinpersona", unassigned.PublicId), ("SINPERSONA", null), ("\tanterior \r", assigned.PublicId), ("—", missing)
        ];
        var instant = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        for (var i=0; i<actors.Length; i++)
            db.Add(new AuditLog { Username=actors[i].Name, SysUserPublicId=actors[i].Id, Timestamp=instant.AddSeconds(i/2),
                Action="LoginSuccess", EventCode=$"AUD-{i:D2}", Source="Resumen", Module=i%2==0 ? "Seguridad" : "Acceso",
                Result=i%3==0 ? "Failed" : "Success" });
        db.Add(new AuditLog { Username="fuera-del-alcance", Source="Otra", Action="LoginSuccess", Result="Success", Timestamp=instant });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-audit-summary", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                { ["SATAxis:ReportExports:Path"]=root }).Build());
            var service = new ReportService(db, artifactStore:store);
            foreach (var code in new[] { "AUD_ACTIVITY", "AUD_LOGIN" })
            {
                const string filters = """{"field_fuente":"Resumen","selectedColumns":"usuario,resultado,codigo","sortBy":"codigo","sortDir":"asc"}""";
                var page = await service.QueryAsync(new(code, FiltersJson:filters, PageSize:100));
                Assert.Equal(11, page.Total); Assert.Equal("5", page.Kpis["Usuarios"]);
                Assert.Equal("7", page.Kpis["Correctos"]); Assert.Equal("4", page.Kpis["Errores"]); Assert.Equal("2", page.Kpis["Módulos"]);
                Assert.Equal("anterior\nAna Pérez", page.Items[0]["usuario"]);
                Assert.Equal("actual\nAna Pérez", page.Items[3]["usuario"]);
                Assert.Equal("actual\nAna Pérez", page.Items[4]["usuario"]);
                Assert.Equal("Sistema", page.Items[5]["usuario"]); Assert.Equal("externo", page.Items[6]["usuario"]);
                Assert.Equal("sinpersona", page.Items[7]["usuario"]); Assert.Equal("anterior\nAna Pérez", page.Items[9]["usuario"]);
                Assert.DoesNotContain(page.Items, row => row.Values.Any(value => value.Contains(unassigned.DisplayName, StringComparison.Ordinal)));
                foreach(var direction in new[] { "asc","desc" })
                {
                    var chronological=filters.Replace("\"sortBy\":\"codigo\"","\"sortBy\":\"fecha\"")
                        .Replace("\"sortDir\":\"asc\"","\"sortDir\":\""+direction+"\"");
                    var whole=await service.QueryAsync(new(code,FiltersJson:chronological,PageSize:100));
                    var last=await service.QueryAsync(new(code,FiltersJson:chronological,Page:3,PageSize:4));
                    Assert.Equal(11,last.Total); Assert.Equal(3,last.Items.Count);
                    Assert.Equal(whole.Items.Skip(8).Select(x => x["codigo"]),last.Items.Select(x => x["codigo"]));
                    var preceding=await service.QueryAsync(new(code,FiltersJson:chronological,Page:4,PageSize:2));
                    Assert.Equal(whole.Items.Skip(6).Take(2).Select(x => x["codigo"]),preceding.Items.Select(x => x["codigo"]));
                }
                var actorPage = await service.QueryAsync(new(code, FiltersJson:"""{"field_fuente":"Resumen","usuario":"Ana Pérez"}""", PageSize:100));
                Assert.Equal(6, actorPage.Total); Assert.Equal("2", actorPage.Kpis["Usuarios"]);
                var errorFilters = filters[..^1]+",\"field_resultado\":\"Error\"}";
                var errors = await service.QueryAsync(new(code, FiltersJson:errorFilters, PageSize:100));
                Assert.Equal(4, errors.Total); Assert.Equal("3", errors.Kpis["Usuarios"]);
                var empty = await service.QueryAsync(new(code, FiltersJson:"""{"field_fuente":"Sin coincidencias"}"""));
                Assert.Equal(0, empty.Total); Assert.Equal("0", empty.Kpis["Usuarios"]);
                var generated = await service.GenerateAsync(new(code, "CSV", FiltersJson:errorFilters));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId==generated.Id);
                Assert.True(generated.Status=="Completed", run.Error);
                await using var file = await store.OpenReadAsync(run.Content);
                using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(file!, System.Text.Encoding.UTF8)
                    { HasFieldsEnclosedInQuotes=true, TrimWhiteSpace=false };
                parser.SetDelimiters(";"); Assert.Equal(3, parser.ReadFields()!.Length);
                var exported = new List<string[]>();
                while (!parser.EndOfData) exported.Add(parser.ReadFields()!);
                Assert.Equal(errors.Items.Select(x => new[] { x["usuario"], x["resultado"], x["codigo"] }), exported);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task GlobalPagesActorsDetailsAndCompleteFilesKeepTheirReportSemantics()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "SOD-P", FirstName = "Ana", LastName = "Pérez", Email = "ana@sod.example.test" };
        var platform = new TechnicalPlatform { Code = "SOD-PL", Name = "Plataforma de la regla" };
        var application = new BusinessApplication { Code = "SOD-APP", Name = "Aplicación de la regla" };
        db.AddRange(person, platform, application, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "aperez", DisplayName = "Alias distinto", Email = person.Email, PersonId = person.Id };
        var account = new Account { Username = "ana-tecnica", TechnicalPlatformId = platform.Id, PersonId = person.Id };
        var roleA = new TechnicalRole { Code = "SOD-A", Name = "Acceso A" };
        var roleB = new TechnicalRole { Code = "SOD-B", Name = "Acceso B" };
        db.AddRange(user, account, roleA, roleB); await db.SaveChangesAsync();
        var rule = new SoDRule { Code = "SOD-TEST", Name = "Regla histórica", TechnicalPlatformId = platform.Id,
            BusinessApplicationId = application.Id, FirstTechnicalRoleId = roleA.Id, SecondTechnicalRoleId = roleB.Id };
        db.Add(rule); await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        for (var index = 0; index < 103; index++)
        {
            db.Add(new SoDViolation { SoDRuleId = rule.Id, AccountId = account.Id, DetectedAt = instant.AddSeconds(index),
                Status = index % 2 == 0 ? "Open" : "Closed", Severity = "High", Details = $"Detección {index:D3}" });
            db.Add(new AuditLog { Username = user.Username, SysUserPublicId = user.PublicId, Timestamp = instant.AddSeconds(index),
                Action = "LoginSuccess", Module = "Seguridad", Result = "Success", Message = $"Importación {index:D3}" });
        }
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-audit-sod-report", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store);
            var sod = await service.QueryAsync(new("SOD_CONFLICTS", FiltersJson: "{\"selectedColumns\":\"persona,cuenta,plataforma_tecnica,aplicacion,detalle,estado\"}", Page: 99999, PageSize: 25));
            Assert.Equal(103, sod.Total); Assert.Equal(5, sod.Page); Assert.Equal(3, sod.Items.Count);
            Assert.Equal("Detección 002", sod.Items[0]["detalle"]);
            Assert.All(sod.Items, row => { Assert.Equal("Ana Pérez", row["persona"]); Assert.Equal(platform.Name, row["plataforma_tecnica"]); Assert.Equal(application.Name, row["aplicacion"]); });
            Assert.Equal("52", sod.Kpis["Abiertos"]); Assert.Equal("51", sod.Kpis["Remediados"]); Assert.Equal("1", sod.Kpis["Personas"]);
            Assert.Equal(52, (await service.QueryAsync(new("SOD_CONFLICTS", FiltersJson: "{\"field_estado\":\"Abierto\"}"))).Total);
            foreach (var code in new[] { "AUD_ACTIVITY", "AUD_LOGIN", "LOAD_EVENTS" })
            {
                const string filters = "{\"selectedColumns\":\"fecha,usuario,accion,mensaje,resultado\"}";
                var page = await service.QueryAsync(new(code, FiltersJson: filters, Page: 99999, PageSize: 25));
                Assert.Equal(103, page.Total); Assert.Equal(5, page.Page); Assert.Equal(3, page.Items.Count);
                Assert.All(page.Items, row => Assert.Equal("aperez\nAna Pérez", row["usuario"]));
                Assert.Equal("Importación 002", page.Items[0]["mensaje"]);
                Assert.Equal("103", page.Kpis[code == "LOAD_EVENTS" ? "Completados" : "Correctos"]);
                if (code != "LOAD_EVENTS") Assert.Equal("1", page.Kpis["Usuarios"]);
                Assert.Equal(103, (await service.QueryAsync(new(code, FiltersJson: "{\"usuario\":\"Ana Pérez\"}"))).Total);
                if (code == "AUD_ACTIVITY")
                {
                    using var detail = JsonDocument.Parse(page.Items[0]["__audit_detail"]);
                    Assert.Equal("Importación 002", detail.RootElement.GetProperty("row").GetProperty("message").GetString());
                }
                foreach (var format in new[] { "CSV", "EXCEL" })
                {
                    if (code == "LOAD_EVENTS")
                    {
                        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                            service.GenerateAsync(new(code, format, FiltersJson: filters)));
                        continue;
                    }
                    var generated = await service.GenerateAsync(new(code, format, FiltersJson: filters));
                    var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                    Assert.True(generated.Status == "Completed", run.Error);
                    if (format == "CSV")
                    {
                        await using var file = await store.OpenReadAsync(run.Content); using var reader = new StreamReader(file!);
                        var text = await reader.ReadToEndAsync();
                        Assert.Contains("Importación 102", text); Assert.Contains("Importación 000", text);
                    }
                    else
                    {
                        var preview = await new ReportWorkbookPreviewService(store).ReadAsync(run, 1, 2, 100);
                        Assert.Equal(104, preview.Total); Assert.Equal(4, preview.Rows.Count);
                        Assert.Contains(preview.Rows, row => row.Contains("Importación 000"));
                    }
                }
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
