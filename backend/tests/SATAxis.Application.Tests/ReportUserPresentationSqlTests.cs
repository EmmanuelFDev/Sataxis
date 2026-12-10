using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportUserPresentationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AUD_ACTIVITY")]
    [InlineData("AUD_LOGIN")]
    public async Task AuditIndicatorsKeepWeightedCountsFiltersAndCompleteExport(string code)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); using var artifacts = new ArtifactDirectory();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        var groups = new[] { ("Success", "Aplicación", 3), ("Completed", "aplicación", 2),
            ("Failed", "", 4), ("failed", "Motor", 2), ("", "\t", 1), ("Pending", "Motor ", 2), ("Success ", "Aplicación ", 1) };
        var instant = DateTimeOffset.UtcNow.AddDays(-1);
        db.AddRange(groups.SelectMany(group => Enumerable.Range(0, group.Item3).Select(index => new AuditLog
        {
            Timestamp = instant.AddSeconds(index), Username = "operador", Action = "LoginSuccess", Result = group.Item1,
            Module = group.Item2, Category = "Auditoría", EventType = "Login", Source = "Resumen SQL"
        })));
        await db.SaveChangesAsync();
        var service = new ReportService(db, artifactStore: artifacts.Store);
        var page = await service.QueryAsync(new(code, PageSize: 3));
        Assert.Equal(15, page.Total); Assert.Equal(3, page.Items.Count);
        Assert.Equal("15", page.Kpis["Eventos"]); Assert.Equal("6", page.Kpis["Correctos"]);
        Assert.Equal("6", page.Kpis["Errores"]); Assert.Equal("1", page.Kpis["Usuarios"]); Assert.Equal("2", page.Kpis["Módulos"]);
        const string filters = "{\"selectedColumns\":\"fecha,usuario,resultado,modulo\",\"column_resultado\":\"Correcto\"}";
        var filtered = await service.QueryAsync(new(code, FiltersJson: filters, PageSize: 3));
        Assert.Equal(5, filtered.Total); Assert.Equal("5", filtered.Kpis["Correctos"]); Assert.Equal("0", filtered.Kpis["Errores"]);
        await service.GenerateAsync(new(code, "CSV", FiltersJson: filters));
        var run = await db.ReportRuns.SingleAsync(); Assert.Equal("Completed", run.Status);
        await using var stream = await service.OpenRunContentAsync(run.PublicId); using var reader = new StreamReader(stream!);
        var csv = await reader.ReadToEndAsync();
        // Estos datos no contienen saltos en celdas: cabecera y las cinco coincidencias, aunque la página muestre tres.
        Assert.Equal(6, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        var empty = await service.QueryAsync(new(code, FiltersJson: "{\"modulo\":\"no-existe\"}"));
        Assert.Equal(0, empty.Total); Assert.All(empty.Kpis.Values, value => Assert.Equal("0", value));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OrganizationUnitCatalogExportKeepsItsVisibleScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); using var artifacts = new ArtifactDirectory();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key,Value = "America/Argentina/Buenos_Aires" });
        var activeType = new OrganizationUnitType { Code = "VIGENTE",Name = "Tipo vigente" };
        var removedType = new OrganizationUnitType { Code = "RETIRADO",Name = "Tipo retirado",IsDeleted = true };
        db.AddRange(activeType,removedType); await db.SaveChangesAsync();
        db.AddRange(new OrganizationUnit { Code = "VISIBLE",Name = "Unidad visible",OrganizationUnitTypeId = activeType.Id },
            new OrganizationUnit { Code = "FUERA",Name = "Unidad fuera del catálogo",OrganizationUnitTypeId = removedType.Id });
        await db.SaveChangesAsync();
        var reports = new ReportService(db,artifactStore:artifacts.Store);
        var filters = "{\"catalogScope\":\"table\",\"selectedColumns\":\"codigo,nombre\"}";
        Assert.Equal(2,(await reports.QueryAsync(new("LIST_ORGANIZATION_UNITS"))).Total);
        var page = await reports.QueryAsync(new("LIST_ORGANIZATION_UNITS",FiltersJson:filters));
        Assert.Equal("VISIBLE",Assert.Single(page.Items)["codigo"]);
        await reports.GenerateAsync(new("LIST_ORGANIZATION_UNITS","CSV",FiltersJson:filters));
        var run = await db.ReportRuns.SingleAsync(x => x.ReportCode == "LIST_ORGANIZATION_UNITS");
        await using var stream = await reports.OpenRunContentAsync(run.PublicId); using var reader = new StreamReader(stream!);
        var csv = await reader.ReadToEndAsync(); Assert.Contains("VISIBLE",csv); Assert.DoesNotContain("FUERA",csv);
        await Assert.ThrowsAsync<ArgumentException>(() => reports.QueryAsync(new("LIST_ORGANIZATION_UNITS",FiltersJson:"{\"catalogScope\":\"invalido\"}")));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AuditExportReadsMoreThanOneWideWindowWithoutLosingFilteredRows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); using var artifacts = new ArtifactDirectory();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key,Value = "America/Argentina/Buenos_Aires" });
        var origin = DateTimeOffset.UtcNow.AddDays(-1);
        var before = JsonSerializer.Serialize(new { observacion = new string('x',9000) });
        var after = JsonSerializer.Serialize(new { observacion = new string('y',9000) });
        db.AddRange(Enumerable.Range(1,1301).Select(i => new AuditLog {
            Timestamp = origin.AddSeconds(i),Username = "exportador",Action = "Actualización",Result = "Success",
            Category = "Auditoría",Source = "Prueba",EventType = "Actualización",EventCode = $"VENTANA-{i:D5}",
            TargetEntityType = "BusinessApplication",OldValuesJson = before,NewValuesJson = after,Justification = i % 3 == 0 ? "fuera" : "conservar"
        }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var reports = new ReportService(db,artifactStore:artifacts.Store);
        var filters = JsonSerializer.Serialize(new { selectedColumns = "codigo,usuario", sortBy = "codigo", sortDir = "desc", field_motivo = "conservar" });
        await reports.GenerateAsync(new("AUD_ACTIVITY","CSV",FiltersJson:filters));
        var run = await db.ReportRuns.SingleAsync(x => x.ReportCode == "AUD_ACTIVITY");
        await using var stream = await reports.OpenRunContentAsync(run.PublicId); using var reader = new StreamReader(stream!);
        var csv = await reader.ReadToEndAsync();
        var keys = System.Text.RegularExpressions.Regex.Matches(csv,@"VENTANA-\d{5}").Select(x => x.Value).ToArray();
        Assert.Equal(Enumerable.Range(1,1301).Where(i => i % 3 != 0).Reverse().Select(i => $"VENTANA-{i:D5}"),keys);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SystemUserListUsesUsernameAndPersonForFilteringOrderingAndExport()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        using var artifacts = new ArtifactDirectory();
        var person = new Person { EmployeeNumber = "FORMATO", FirstName = "\t Ana\r", LastName = "Pérez\n " };
        var same = new Person { EmployeeNumber = "MISMO", FirstName = "SERVICIO", LastName = "" };
        db.AddRange(person, same, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUser { Username = "aperez", Email = "aperez@ejemplo.test", PersonId = person.Id, DisplayName = "Etiqueta obsoleta" },
            new SysUser { Username = "servicio", Email = "servicio@ejemplo.test", PersonId = same.Id, DisplayName = "Etiqueta obsoleta" },
            new SysUser { Username = "zrobot", Email = "zrobot@ejemplo.test", DisplayName = "Etiqueta obsoleta" });
        await db.SaveChangesAsync();
        var reports = new ReportService(db, artifactStore: artifacts.Store);
        var filters = JsonSerializer.Serialize(new { selectedColumns = "nombre,usuario", sortBy = "nombre", sortDir = "desc" });
        var page = await reports.QueryAsync(new("LIST_SYS_USERS", PageSize:100, FiltersJson:filters));
        Assert.Equal(3,page.Total);
        Assert.Equal(new[] { "zrobot", "servicio", ReportUserPresentation.Format("aperez", person.FullName) },page.Items.Select(row => row["nombre"]));
        Assert.All(page.Items,row => Assert.Equal(row["nombre"],row["usuario"]));
        var found = await reports.QueryAsync(new("LIST_SYS_USERS", FiltersJson:JsonSerializer.Serialize(new { search = "Pérez", selectedColumns = "usuario" })));
        Assert.Equal(ReportUserPresentation.Format("aperez",person.FullName), Assert.Single(found.Items)["usuario"]);
        Assert.Empty((await reports.QueryAsync(new("LIST_SYS_USERS", FiltersJson:"{\"search\":\"Etiqueta obsoleta\"}"))).Items);
        await reports.GenerateAsync(new("LIST_SYS_USERS", "CSV", FiltersJson:filters));
        var run = await db.ReportRuns.SingleAsync(x => x.ReportCode == "LIST_SYS_USERS");
        await using var stream = await reports.OpenRunContentAsync(run.PublicId);
        using var reader = new StreamReader(stream!);
        var csv = await reader.ReadToEndAsync();
        Assert.Contains(ReportUserPresentation.Format("aperez",person.FullName),csv);
        Assert.DoesNotContain("Etiqueta obsoleta",csv); Assert.DoesNotContain("servicio\nSERVICIO",csv);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlUserProjectionAndFrozenApprovalActorsKeepCanonicalNames()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        using var artifacts = new ArtifactDirectory();
        var reports = new ReportService(db, artifactStore: artifacts.Store);
        var person = new Person { EmployeeNumber = "RPT-USR", FirstName = "Ana", LastName = "Pérez", Email = "ana@ejemplo.test" };
        db.AddRange(person, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "aperez", PersonId = person.Id, DisplayName = "Nombre que no es fuente", Email = person.Email };
        var unlinked = new SysUser { Username = "servicio", DisplayName = "No es una Persona", Email = "servicio@ejemplo.test" };
        db.AddRange(user, unlinked); await db.SaveChangesAsync();
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador de prueba", IsActive = true };
        db.Add(role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();

        var queries = new UserQueryCapture();
        await using (var read = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(queries).Options))
        {
            var profiles = await ReportUserPresentation.ReadAsync(read, [user.Id], [unlinked.PublicId], ["aperez"]);
            Assert.Equal(2, profiles.Count);
            Assert.Equal("Ana Pérez", profiles.Single(x => x.Id == user.PublicId).PersonName);
            Assert.Empty(profiles.Single(x => x.Id == unlinked.PublicId).PersonName);
            Assert.Single(queries.Sql);
            Assert.DoesNotContain("Password", queries.Sql[0], StringComparison.OrdinalIgnoreCase);
        }
        db.AddRange(Enumerable.Range(0, 30).Select(_ => new AuditLog
        { Username = user.Username, SysUserPublicId = user.PublicId, Action = "Login", Module = "AUT", Result = "Success" }));
        await db.SaveChangesAsync();
        var audited = await new ReportService(db).QueryAsync(new("AUD_LOGIN", FiltersJson: "{\"usuario\":\"Ana Pérez\",\"selectedColumns\":\"usuario\"}", PageSize: 200));
        Assert.Equal(30, audited.Total); Assert.All(audited.Items, row => Assert.Equal("aperez\nAna Pérez", row["usuario"]));
        var exported = await reports.GenerateAsync(new("AUD_LOGIN", "CSV",
            FiltersJson: "{\"selectedColumns\":\"usuario\",\"usuario\":\"Ana Pérez\"}"));
        Assert.True(exported.Status == "Completed", (await db.ReportRuns.SingleAsync(x => x.ReportCode == "AUD_LOGIN")).Error);
        var csvRun = await db.ReportRuns.SingleAsync(x => x.ReportCode == "AUD_LOGIN");
        await using (var stream = await reports.OpenRunContentAsync(csvRun.PublicId))
        using (var reader = new StreamReader(stream!))
            Assert.Contains("aperez\nAna Pérez", await reader.ReadToEndAsync());
        var html = await reports.GenerateAsync(new("AUD_ACTIVITY", "HTML", FiltersJson: "{\"selectedColumns\":\"usuario\"}"));
        Assert.Equal("Completed", html.Status);
        var htmlRun = await db.ReportRuns.SingleAsync(x => x.ReportCode == "AUD_ACTIVITY");
        await using (var stream = await reports.OpenRunContentAsync(htmlRun.PublicId))
        using (var reader = new StreamReader(stream!))
            Assert.Contains("aperez<br>Ana Pérez", System.Net.WebUtility.HtmlDecode(await reader.ReadToEndAsync()));
        var excel = await reports.GenerateAsync(new("AUD_LOGIN", "EXCEL", FiltersJson: "{\"selectedColumns\":\"usuario\"}"));
        Assert.Equal("Completed", excel.Status);
        var workbook = await db.ReportRuns.SingleAsync(x => x.Format == "EXCEL");
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        await using (var stream = await reports.OpenRunContentAsync(workbook.PublicId))
        using (var reader = ExcelDataReader.ExcelReaderFactory.CreateReader(stream!))
        {
            var found = 0;
            do
            {
                if (reader.Name != "Resultados") continue;
                Assert.True(reader.Read());
                while (reader.Read()) { Assert.Equal("aperez\nAna Pérez", reader.GetString(0)); found++; }
            } while (reader.NextResult());
            Assert.Equal(30, found);
        }

        var app = new BusinessApplication { Code = "RPT-RESOURCE", Name = "Recurso temporal" };
        var policy = new ActionGovernancePolicy { Code = "RPT-POLICY", Name = "Política temporal", Status = GovernancePolicyStatuses.Inactive,
            EntityType = nameof(BusinessApplication), OperationType = "UpdateAttributes", RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = user.PublicId, Label = "Etiqueta ajena" }] };
        db.AddRange(app, policy); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(BusinessApplication), EntityId = app.Id, OperationType = "UpdateAttributes",
            Status = ExecutionQueueStatuses.Paused, RequestedBySysUserId = user.Id,
            PayloadJson = JsonSerializer.Serialize(new { requiredApprovalCount = 1,
                approvalLevels = new[] { new { userId = user.PublicId, label = "Etiqueta ajena" } }, allowRequesterSelfApproval = true,
                actionGovernancePolicyId = policy.PublicId, actionGovernancePolicyName = policy.Name }) };
        db.Add(queue); await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == queue.PublicId);
        var frozenCodes = JsonSerializer.Deserialize<ApprovalReportSnapshot>(flow.ReportSnapshotJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("RPT-RESOURCE", frozenCodes.ResourceCode);
        Assert.Equal("RPT-POLICY", frozenCodes.PolicyCode);
        app.Code = "RPT-RESOURCE-CHANGED";
        policy.Code = "RPT-POLICY-CHANGED";
        person.FirstName = "Nombre posterior"; user.Username = "renombrado"; await db.SaveChangesAsync();
        await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId, new Actor(user), true, "Decisión de prueba", default, flow.PublicId, 1);
        await db.SaveChangesAsync();
        person.FirstName = "Último nombre"; user.Username = "ultimo"; await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        foreach (var detail in new[] { "decisiones", "solicitudes" })
        {
            var page = await new ReportService(db).QueryAsync(new("APPROVAL_HISTORY",
                FiltersJson: JsonSerializer.Serialize(new { detalle = detail,
                    selectedColumns = "solicitante,designado,decisor,codigo_recurso,codigo_politica" })));
            var row = Assert.Single(page.Items);
            Assert.Equal("aperez\nAna Pérez", row["solicitante"]);
            Assert.Equal("aperez\nAna Pérez", row["designado"]);
            Assert.Equal("renombrado\nNombre posterior Pérez", row["decisor"]);
            Assert.Equal("RPT-RESOURCE", row["codigo_recurso"]);
            Assert.Equal("RPT-POLICY", row["codigo_politica"]);
        }
        var defaults = await new ReportService(db).QueryAsync(new("APPROVAL_HISTORY"));
        Assert.DoesNotContain(defaults.Columns, column => column.Key is "codigo_recurso" or "codigo_politica");
    }

    private sealed class ArtifactDirectory : IDisposable
    {
        private const string Prefix = "SATAxisReportUsers_";
        private readonly string _root = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N"));
        public ReportArtifactStore Store { get; }
        public ArtifactDirectory() => Store = new ReportArtifactStore(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = _root }).Build());
        public void Dispose()
        {
            var full = Path.GetFullPath(_root);
            var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + Path.DirectorySeparatorChar;
            var leaf = Path.GetFileName(full);
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase)
                || !leaf.StartsWith(Prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(leaf[Prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite el directorio temporal de esta prueba.");
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        }
    }

    private sealed class UserQueryCapture : DbCommandInterceptor
    {
        internal List<string> Sql { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Sql.Add(command.CommandText); return ValueTask.FromResult(result); }
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => "sesion-anterior";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "report-users";
        public string RequestPath => "/prueba";
        public string HttpMethod => "POST";
    }
}
