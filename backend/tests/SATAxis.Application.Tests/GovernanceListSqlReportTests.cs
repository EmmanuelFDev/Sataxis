using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class GovernanceListSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WindowsPreserveGlobalDatesNumericOrderIndicatorsAndCertificationSheets()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var campaigns = Enumerable.Range(0, 105).Select(index => new CertificationCampaign { Code = $"CP-{index:D3}",
            Name = $"Campaña {104-index:D3}", Type = "PrivilegedAccounts",
            Status = index % 2 == 0 ? CertificationCampaignStatuses.Completed : CertificationCampaignStatuses.Draft }).ToArray();
        db.AddRange(campaigns); await db.SaveChangesAsync();
        var process = new BusinessProcess { Code = "PROC-REPORT", Name = "Proceso relacionado" };
        var approvers = Enumerable.Range(0, 10).Select(index => new SysUser { Username = $"aprobador-{index:D2}", Email = $"aprobador{index}@reportes.example.test", IsActive = true }).ToArray();
        var apps = Enumerable.Range(0, 105).Select(index => new BusinessApplication { Code = $"APP-{index:D3}", Name = $"Aplicación {104-index:D3}",
            Criticality = index % 4 == 0 ? "High" : index % 4 == 1 ? "Low" : index % 4 == 2 ? "" : "Especial", Status = index % 2 == 0 ? "Active" : "Inactive" }).ToArray();
        db.Add(process); db.AddRange(apps); db.AddRange(approvers); await db.SaveChangesAsync();
        db.AddRange(apps.Where((_, index) => index % 2 == 0).Select(app => new BusinessApplicationBusinessProcess { BusinessApplicationId = app.Id, BusinessProcessId = process.Id }));
        var deviations = Enumerable.Range(0, 105).Select(index => new AccessDeviation { DeviationNumber = $"DV-{index:D3}",
            Severity = index % 2 == 0 ? "High" : "Low", Status = index % 2 == 0 ? "Open" : "Closed",
            SourceDetectedAt = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero).AddTicks(index * 1000) }).ToArray();
        db.AddRange(deviations); await db.SaveChangesAsync();
        for (var index = 0; index < 105; index++)
        {
            db.Add(new CertificationCampaignRun { CertificationCampaignId = campaigns[index].Id, RunNumber = $"RUN-{index:D3}",
                EvaluatedCount = index, MissingCount = index % 4, Status = "Completed",
                StartedAt = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero).AddTicks(index * 1000),
                FinishedAt = index % 3 == 0 ? null : new DateTimeOffset(2026, 11, 1, 11, 0, 0, TimeSpan.Zero).AddTicks(index * 1000) });
            db.Add(new AccessPolicyException { AccessDeviationId = deviations[index].Id, Justification = $"Motivo {104-index:D3}",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1).AddTicks(index * 1000) });
            db.Add(new ActionGovernancePolicy { Code = $"ACT-{index:D3}", Name = $"Acción {104-index:D3}", EntityType = nameof(Person),
                OperationType = "Update", RequiredApprovalCount = index % 3 == 0 ? 0 : index % 11, ExecutionMode = index % 3 == 0 ? "Immediate" : "Governed",
                ApprovalLevels = approvers.Take(index % 3 == 0 ? 0 : index % 11).Select(user => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList() });
            db.Add(new AccessGovernancePolicy { Code = $"ACC-{index:D3}", Name = $"Acceso {104-index:D3}", RequiredApprovalCount = index % 11,
                MinimumCriticality = index % 2 == 0 ? "High" : "Low",
                ApprovalLevels = approvers.Take(index % 11).Select(user => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList() });
            db.Add(new AccessRemediationTask { TaskNumber = $"RM-{index:D3}", Status = index % 2 == 0 ? "Verified" : "Created",
                DueDate = index % 3 == 0 ? null : DateTimeOffset.UtcNow.AddDays(1).AddTicks(index * 1000) });
        }
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-governance-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store,
                currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_APPLICATIONS"));
            var presenter = new ReportValuePresenter();
            foreach (var (code, builder, columns, sort) in new[]
            {
                ("LIST_CERTIFICATION_CAMPAIGNS", "BuildCertificationCampaignsListRowsAsync", "nombre,codigo,tipo,modo_ejecucion,creado,modificado,estado", "nombre"),
                ("LIST_CERTIFICATION_RUNS", "BuildCertificationRunsListRowsAsync", "campaña,run_id,inicio_ejecucion,fin_ejecucion,items_evaluados,desvios_detectados,estado", "fin_ejecucion"),
                ("LIST_ACCESS_DEVIATIONS", "BuildAccessDeviationsListRowsAsync", "deteccion,tipo,persona,cuenta,criticidad,detectado,estado", "detectado"),
                ("LIST_ACCESS_POLICY_EXCEPTIONS", "BuildAccessPolicyExceptionsListRowsAsync", "persona,cuenta,justificacion,vencimiento,creado,estado", "justificacion"),
                ("LIST_ACTION_GOVERNANCE_POLICIES", "BuildActionGovernancePoliciesListRowsAsync", "nombre,codigo,entidad,operacion,modo_ejecucion,requisitos,estado", "requisitos"),
                ("LIST_ACCESS_GOVERNANCE_POLICIES", "BuildAccessGovernancePoliciesListRowsAsync", "nombre,codigo,alcance,requisitos,otorgamiento,revocacion,criticidad,estado", "requisitos"),
                ("LIST_ACCESS_REMEDIATION_TASKS", "BuildAccessRemediationTasksListRowsAsync", "operacion,numero_tarea,persona,cuenta,aplicacion,acceso,creado,vencimiento,ejecutada,verificada,estado", "vencimiento"),
                ("LIST_APPLICATIONS", "BuildApplicationListRowsAsync", "nombre,codigo,procesos_negocio,criticidad,tareas_pendientes,estado", "criticality")
            })
            {
                foreach (var direction in new[] { "asc", "desc" })
                {
                    var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["sortBy"] = sort, ["sortDir"] = direction };
                    var method = typeof(ReportService).GetMethod(builder, BindingFlags.Instance | BindingFlags.NonPublic)!;
                    object?[] arguments = code == "LIST_CERTIFICATION_RUNS" ? [filters, null, null, int.MaxValue, CancellationToken.None, null]
                        : code == "LIST_APPLICATIONS" ? [filters, int.MaxValue, CancellationToken.None] : [filters, int.MaxValue, CancellationToken.None, null];
                    var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                    var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, arguments)!;
                    var kpiMethod = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.Static | BindingFlags.NonPublic)!;
                    var kpis = (IReadOnlyDictionary<string, string>)kpiMethod.Invoke(null, [code, expected])!;
                    Assert.Equal(105, page.Total); Assert.Equal(5, page.Page); Assert.Equal(5, page.Items.Count);
                    Assert.Equal(kpis.OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
                    var keys = columns.Split(',');
                    var tail = expected.Skip(100).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc));
                    Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                }
                var (filterColumn, filterValue) = code switch
                {
                    "LIST_CERTIFICATION_CAMPAIGNS" => ("nombre", "Campaña 104"),
                    "LIST_CERTIFICATION_RUNS" => ("campaña", "Campaña 104"),
                    "LIST_ACCESS_DEVIATIONS" => ("deteccion", "DV-000"),
                    "LIST_ACCESS_POLICY_EXCEPTIONS" => ("justificacion", "Motivo 104"),
                    "LIST_ACTION_GOVERNANCE_POLICIES" => ("nombre", "Acción 104"),
                    "LIST_ACCESS_GOVERNANCE_POLICIES" => ("nombre", "Acceso 104"),
                    "LIST_ACCESS_REMEDIATION_TASKS" => ("numero_tarea", "RM-000"),
                    _ => ("codigo", "APP-000")
                };
                foreach (var prefix in new[] { "column_", "field_" })
                {
                    var filteredValues = new Dictionary<string, string> { ["selectedColumns"] = columns, [prefix + filterColumn] = filterValue };
                    var filteredPage = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filteredValues), PageSize: 20));
                    Assert.Equal(1, filteredPage.Total);
                    Assert.Equal(filterValue, Assert.Single(filteredPage.Items)[filterColumn]);
                    filteredValues[prefix + filterColumn] = "Sin coincidencias";
                    var empty = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filteredValues), PageSize: 20));
                    Assert.Equal(0, empty.Total); Assert.Empty(empty.Items);
                }
                var filteredExport = await service.GenerateAsync(new(code, "CSV", FiltersJson: JsonSerializer.Serialize(
                    new Dictionary<string, string> { ["selectedColumns"] = columns, ["column_" + filterColumn] = filterValue })));
                var filteredRun = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == filteredExport.Id);
                Assert.True(filteredExport.Status == "Completed", filteredRun.Error);
                await using (var file = await store.OpenReadAsync(filteredRun.Content))
                using (var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(file!, System.Text.Encoding.UTF8)
                    { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false })
                {
                    parser.SetDelimiters(";"); Assert.NotNull(parser.ReadFields());
                    var exported = parser.ReadFields(); Assert.NotNull(exported);
                    Assert.Equal(filterValue, exported![Array.IndexOf(columns.Split(','), filterColumn)]);
                    Assert.True(parser.EndOfData);
                }
                var generated = await service.GenerateAsync(new(code, "EXCEL", FiltersJson: JsonSerializer.Serialize(new { selectedColumns = columns })));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                Assert.True(generated.Status == "Completed", run.Error);
                var preview = await new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 2, 100);
                Assert.Equal(106, preview.Total); Assert.Equal(6, preview.Rows.Count);
                if (code.StartsWith("LIST_CERTIFICATION", StringComparison.Ordinal))
                {
                    Assert.Equal(5, preview.SheetNames.Count);
                    for (var sheet = 1; sheet < 5; sheet++)
                        Assert.Equal(1, (await new ReportWorkbookPreviewService(store).ReadAsync(run, sheet, 1, 100)).Total);
                }
            }
            Assert.Equal(53, (await service.QueryAsync(new("LIST_APPLICATIONS", FiltersJson: JsonSerializer.Serialize(new { businessProcessId = process.PublicId })))).Total);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WideValidAuditRowsShrinkTheReadWindowAndKeepEveryCsvRow()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var text = new string('x', 250_000);
        for (var index = 0; index < 40; index++)
            db.Add(new AuditLog { Action = "LoginSuccess", Username = "ancho", Message = $"Evento ancho {index:D3}",
                OldValuesJson = JsonSerializer.Serialize(new { detalle = text }), Result = "Success" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-wide-report", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store);
            var page = await service.QueryAsync(new("AUD_LOGIN", FiltersJson: "{\"selectedColumns\":\"usuario\"}"));
            Assert.Equal(40, page.Total); Assert.Equal(25, page.Items.Count);
            var generated = await service.GenerateAsync(new("AUD_LOGIN", "CSV", FiltersJson: "{\"selectedColumns\":\"mensaje\"}"));
            var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
            Assert.True(generated.Status == "Completed", run.Error);
            await using var file = await store.OpenReadAsync(run.Content); using var reader = new StreamReader(file!);
            Assert.NotNull(await reader.ReadLineAsync());
            var values = new HashSet<string>(); string? line;
            while ((line = await reader.ReadLineAsync()) is not null) values.Add(line.Trim('"'));
            Assert.Equal(40, values.Count);
            for (var index = 0; index < 40; index++) Assert.Contains($"Evento ancho {index:D3}", values);
            // «antes» necesita el formateador de dominio y mantiene la ruta de
            // ventanas adaptativas, aunque «mensaje» solo pueda salir por SQL.
            var detailed=await service.GenerateAsync(new("AUD_LOGIN","CSV",FiltersJson:"{\"selectedColumns\":\"mensaje,antes\"}"));
            var detailedRun=await db.ReportRuns.AsNoTracking().SingleAsync(row=>row.PublicId==detailed.Id);
            Assert.True(detailed.Status=="Completed",detailedRun.Error);
            await using var detailedFile=await store.OpenReadAsync(detailedRun.Content);
            using var parser=new Microsoft.VisualBasic.FileIO.TextFieldParser(detailedFile!,System.Text.Encoding.UTF8)
                { HasFieldsEnclosedInQuotes=true,TrimWhiteSpace=false };
            parser.SetDelimiters(";"); Assert.Equal(2,parser.ReadFields()!.Length);
            var detailedMessages=new HashSet<string>();
            while(!parser.EndOfData)
            {
                var fields=parser.ReadFields()!; Assert.Equal(2,fields.Length);
                // Login no es un cambio de datos: Antes debe conservar «—».
                Assert.Equal("—",fields[1]); detailedMessages.Add(fields[0]);
            }
            Assert.Equal(values.OrderBy(x=>x),detailedMessages.OrderBy(x=>x));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
