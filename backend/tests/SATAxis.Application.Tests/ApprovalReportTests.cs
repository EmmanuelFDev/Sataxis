using System.Text.Json;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ApprovalReportTests
{
    private static readonly DateTimeOffset Requested = DateTimeOffset.Parse("2026-10-10T12:00:00Z");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void InitialSchemaMatchesApprovalHistoryModel()
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=master;Integrated Security=True;Encrypt=False").Options);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlHistoryPreservesCyclesPoliciesDatesFrozenActorsAndExports()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await SeedActorAsync(db);
        var service = new ReportService(db);
        Assert.Equal(0, (await service.QueryAsync(new("APPROVAL_HISTORY"))).Total);
        var source = Guid.NewGuid();
        var cycle = Guid.NewGuid();
        var first = Flow(source, cycle, "Perfil", "Superseded", 2);
        first.IsCurrent = false;
        var second = Flow(source, cycle, "Membresías", "Cancelled", 1);
        second.IsCurrent = false;
        second.Levels = [new() { GroupId = Guid.NewGuid(), Label = "Grupo histórico" }];
        db.AddRange(first, second, Flow(source, Guid.NewGuid(), "Perfil", "Pending", 1));
        await db.SaveChangesAsync();
        await db.ApprovalWorkflows.Where(x => x.ReportCycleId == cycle).ExecuteUpdateAsync(
            x => x.SetProperty(w => w.CreatedAt, Requested.AddHours(1)));
        db.AddRange(Vote(first, 1, "Approved"), Vote(first, 2, "Rejected"));
        await db.SaveChangesAsync();

        var fields = "solicitud,ciclo,solicitante,nombre_solicitante,email_solicitante,decision,decisor,nombre_decisor,email_decisor,fecha_decision,designado,tipo_designado,nivel,comentario,resultado_solicitud,contexto_afectado";
        var filters = new Dictionary<string, string> { ["field_ciclo"] = cycle.ToString(), ["selectedColumns"] = fields };
        async Task<ReportPageDto> Query(Dictionary<string, string>? values = null, int page = 1, int pageSize = 25,
            DateTimeOffset? from = null, DateTimeOffset? to = null, string? sort = null, string? direction = null) =>
            await service.QueryAsync(new("APPROVAL_HISTORY", from, to, JsonSerializer.Serialize(values ?? filters), page, pageSize, sort, direction));
        var levels = await Query(pageSize: 1);
        Assert.Equal(3, levels.Total); Assert.Single(levels.Items);
        Assert.Equal("1", levels.Kpis["Rechazadas"]); Assert.Equal("0", levels.Kpis["Aprobadas"]);
        Assert.Equal("Solicitante histórico", levels.Items[0]["nombre_solicitante"]);
        Assert.Equal("original@ejemplo.test", levels.Items[0]["email_solicitante"]);
        Assert.Equal("Nombre decisor 1", levels.Items[0]["nombre_decisor"]);
        Assert.Equal("Comentario íntegro 1", levels.Items[0]["comentario"]);
        Assert.Equal(3, (await Query(page: 99, pageSize: 1)).Page);
        var unvoted = (await Query()).Items.Single(x => x["tipo_designado"] == "Grupo");
        Assert.Equal("Grupo histórico", unvoted["designado"]);
        Assert.Equal("Sin decisión", unvoted["decisor"]);
        Assert.Equal("No intervino; propuesta rechazada", unvoted["decision"]);
        Assert.Equal("Sin decisión", (await Query(sort: "nivel", direction: "desc")).Items.Last()["decisor"]);
        var scoped = new Dictionary<string, string>(filters) { ["solicitante"] = "original@ejemplo.test", ["decisor"] = "decisor2@ejemplo.test", ["persona"] = "LEGAJO-1" };
        Assert.Equal("Rechazada", Assert.Single((await Query(scoped)).Items)["decision"]);
        foreach (var basis in new[] { "solicitud", "ciclo", "resolucion", "decision" })
        {
            var range = new Dictionary<string, string>(filters) { ["criterio_fecha"] = basis };
            Assert.Equal(basis == "decision" ? 2 : 3, (await Query(range, from: Requested.AddMinutes(-1), to: Requested.AddHours(4))).Total);
            Assert.Equal(0, (await Query(range, from: Requested.AddYears(-1), to: Requested.AddMonths(-1))).Total);
        }
        var narrowDecision = new Dictionary<string, string>(filters) { ["criterio_fecha"] = "decision" };
        Assert.Equal("Rechazada", Assert.Single((await Query(narrowDecision, from: Requested.AddHours(2.5), to: Requested.AddHours(3.5))).Items)["decision"]);
        narrowDecision["detalle"] = "solicitudes"; narrowDecision["selectedColumns"] = "politica,decisor,niveles_requeridos,niveles_resueltos";
        var request = Assert.Single((await Query(narrowDecision, from: Requested.AddHours(2.5), to: Requested.AddHours(3.5))).Items);
        Assert.Contains("Perfil", request["politica"]); Assert.Contains("Membresías", request["politica"]);
        Assert.Contains("decisor-1", request["decisor"]); Assert.Contains("decisor-2", request["decisor"]);
        Assert.Equal("3", request["niveles_requeridos"]); Assert.Equal("2", request["niveles_resueltos"]);
        var requests = new Dictionary<string, string>(filters) { ["detalle"] = "solicitudes", ["selectedColumns"] = "justificacion,observaciones" };
        var requested = Assert.Single((await Query(requests)).Items);
        Assert.Equal("Motivo", requested["justificacion"]); Assert.Equal("Observación", requested["observaciones"]);
        var onlyRejections = new Dictionary<string, string>(filters) { ["decision"] = "Rechazada" };
        Assert.Equal("decisor-2\nNombre decisor 2", Assert.Single((await Query(onlyRejections)).Items)["decisor"]);
        onlyRejections["detalle"] = "solicitudes"; onlyRejections["selectedColumns"] = "decisor";
        Assert.Contains("decisor-1", Assert.Single((await Query(onlyRejections)).Items)["decisor"]);
        await Assert.ThrowsAsync<ArgumentException>(() => Query(new() { ["detalle"] = "cambios" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Query(new() { ["detalle"] = "inválido" }));

        await VerifyFrozenCaptureAndReopeningAsync(db);
        await using (var read = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new PayloadReadGuard()).Options))
        {
            Assert.Equal(3, (await new ReportService(read).QueryAsync(new("APPROVAL_HISTORY", FiltersJson: JsonSerializer.Serialize(filters)))).Total);
        }
        await VerifyExportAsync(db, "EXCEL", filters, expectedRows: 3);
        await VerifyExportAsync(db, "JSON", requests, expectedRows: 1);
    }

    [Fact]
    public async Task ApprovedCyclesKeepAllActorsAndRequestReasonsWithoutFieldChanges()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var flow = Flow(Guid.NewGuid(), Guid.NewGuid(), "Trece niveles", "Superseded", 13);
        flow.IsCurrent = false;
        db.Add(flow); await db.SaveChangesAsync();
        db.AddRange(Enumerable.Range(1, 13).Select(level => Vote(flow, level, "Approved"))); await db.SaveChangesAsync();
        var service = new ReportService(db);
        var report = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson: "{\"detalle\":\"solicitudes\",\"selectedColumns\":\"decisor,resultado_solicitud,justificacion,observaciones\"}"));
        var row = Assert.Single(report.Items); Assert.Equal("Aprobada", row["resultado_solicitud"]);
        Assert.Contains("decisor-13", row["decisor"]);
        var detail = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson: "{\"selectedColumns\":\"solicitante,decisor,comentario\"}"));
        Assert.Equal(13, detail.Total);
        Assert.Equal("solicitante-histórico\nSolicitante histórico", detail.Items[0]["solicitante"]);
        Assert.Equal("Comentario íntegro 13", detail.Items.Single(item => item["decisor"].StartsWith("decisor-13\n", StringComparison.Ordinal))["comentario"]);
        Assert.Equal("Motivo", row["justificacion"]); Assert.Equal("Observación", row["observaciones"]);
        Assert.DoesNotContain("campo", row.Keys); Assert.DoesNotContain("cambios", row.Keys);
    }

    [Fact]
    public async Task ModelApprovalShowsTheDecisionApartFromTheFrozenRequestTitle()
    {
        await using var db = MemoryDb();
        await SeedActorAsync(db);
        const string operation = "Trasladar Unidad/Posición · Identidad";
        const string description = "Movimiento temporal con retorno · Alcance inicial: 1 Identidades";
        var flow = Flow(Guid.NewGuid(), Guid.NewGuid(), "Traslados", "Pending", 1);
        flow.ResourceType = nameof(PersonOrganizationalAssignment);
        flow.Title = $"{operation} · Pendiente de aprobación · {description}";
        var snapshot = JsonSerializer.Deserialize<ApprovalReportSnapshot>(flow.ReportSnapshotJson, Json)!;
        flow.ReportSnapshotJson = JsonSerializer.Serialize(snapshot with
        {
            Context = snapshot.Context with { Operation = operation, Resource = flow.Title },
            Targets = null
        }, Json);
        var original = flow.ReportSnapshotJson;
        var other = Flow(Guid.NewGuid(), Guid.NewGuid(), "Otro", "Pending", 1);
        other.ResourceType = nameof(CostCenter);
        const string resourceName = "Centro Pendiente de aprobación";
        other.ReportSnapshotJson = JsonSerializer.Serialize(snapshot with
        {
            Context = snapshot.Context with { Resource = resourceName }, Targets = null
        }, Json);
        db.AddRange(flow, other);
        await db.SaveChangesAsync();
        var service = new ReportService(db);
        async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> Query() =>
            (await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson:
                """{"selectedColumns":"solicitud,recurso,decision,resultado_solicitud"}"""))).Items;

        var pending = Assert.Single((await Query()).Where(row => row["solicitud"] == flow.SourceId.ToString()));
        Assert.Equal("Pendiente", pending["decision"]);
        Assert.Equal(description, pending["recurso"]);
        flow.Status = "Approved";
        db.Add(Vote(flow, 1, "Approved"));
        await db.SaveChangesAsync();
        var rows = await Query();
        var approved = Assert.Single(rows.Where(row => row["solicitud"] == flow.SourceId.ToString()));
        Assert.Equal("Aprobada", approved["decision"]);
        Assert.Equal("Aprobada", approved["resultado_solicitud"]);
        Assert.Equal(description, approved["recurso"]);
        Assert.Equal(resourceName, Assert.Single(rows.Where(row => row["solicitud"] == other.SourceId.ToString()))["recurso"]);
        Assert.Equal(original, flow.ReportSnapshotJson);
    }

    [Fact]
    public async Task ResourceTypeUsesCanonicalLabelFilterAndDefaultDescendingRequestDate()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var older = Flow(Guid.NewGuid(), Guid.NewGuid(), "Anterior", "Pending", 1);
        var newer = Flow(Guid.NewGuid(), Guid.NewGuid(), "Reciente", "Pending", 1);
        older.ResourceType = nameof(CostCenter);
        newer.ResourceType = nameof(CostCenter);
        var olderSnapshot = JsonSerializer.Deserialize<ApprovalReportSnapshot>(older.ReportSnapshotJson, Json)!;
        var newerSnapshot = JsonSerializer.Deserialize<ApprovalReportSnapshot>(newer.ReportSnapshotJson, Json)!;
        older.ReportSnapshotJson = JsonSerializer.Serialize(olderSnapshot with
        {
            RequestedAt = Requested.AddDays(-1),
            Context = olderSnapshot.Context with { Resource = "Centro anterior (CC-0)" },
            ResourceCode = "CC-0"
        }, Json);
        newer.ReportSnapshotJson = JsonSerializer.Serialize(newerSnapshot with
        {
            RequestedAt = Requested.AddDays(1),
            Context = newerSnapshot.Context with { Resource = "Centro reciente (CC-1)" },
            ResourceCode = "CC-1"
        }, Json);
        db.AddRange(older, newer); await db.SaveChangesAsync();

        var service = new ReportService(db);
        var page = await service.QueryAsync(new("APPROVAL_HISTORY",
            FiltersJson: "{\"selectedColumns\":\"solicitud,fecha_solicitud,tipo_recurso,recurso\"}"));
        Assert.Equal(newer.SourceId.ToString(), page.Items[0]["solicitud"]);
        Assert.Equal("Centro de costo", page.Items[0]["tipo_recurso"]);
        Assert.Equal("Centro reciente", page.Items[0]["recurso"]);

        var filtered = await service.QueryAsync(new("APPROVAL_HISTORY",
            FiltersJson: "{\"tipo_recurso\":\"CostCenter\",\"selectedColumns\":\"tipo_recurso,recurso\"}"));
        Assert.Equal(2, filtered.Total);
        Assert.All(filtered.Items, item => Assert.Equal("Centro de costo", item["tipo_recurso"]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.QueryAsync(new("APPROVAL_HISTORY",
            FiltersJson: "{\"tipo_recurso\":\"TipoInventado\"}")));
    }

    [Fact]
    public async Task SimplifiedReportExportsFrozenContextWithoutRetiredColumns()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var flow = Flow(Guid.NewGuid(), Guid.NewGuid(), "Pendiente", "Pending", 2);
        var frozen = JsonSerializer.Deserialize<ApprovalReportSnapshot>(flow.ReportSnapshotJson, Json)!;
        var targets = new ApprovalReportTargets(
            new(Guid.NewGuid(), "LEG-125", "Ana Histórica"), new(Guid.NewGuid(), "ana", "ana"),
            new(Guid.NewGuid(), "COM", "Comercial histórico"), new(Guid.NewGuid(), "SQL", "SQL histórico"),
            new(Guid.NewGuid(), "CON", "Conector histórico"), new(Guid.NewGuid(), "ROL", "Cajero histórico"),
            new(Guid.NewGuid(), "PERM", "Consultar histórico"));
        flow.ReportSnapshotJson = JsonSerializer.Serialize(frozen with { Targets = targets, ResourceCode = "REC-HIST", PolicyCode = "POL-HIST" }, Json);
        db.Add(flow); await db.SaveChangesAsync();
        var retired = "inicio_ciclo,accion_politica,decisiones,autoaprobacion,autoaprobacion_permitida,vigencia_flujo,estado_flujo,flujo,tipo_solicitud,estado_ejecucion,inicio_ejecucion,fin_ejecucion,fecha_verificacion,evidencia,error,solicitud_padre,correlacion_tecnica,propuesta,persona,legajo,cuenta,aplicacion,plataforma_tecnica,conector,rol_tecnico,permiso_tecnico,persona_id,cuenta_id,aplicacion_id,plataforma_tecnica_id,conector_id,rol_tecnico_id,permiso_tecnico_id,efecto_solicitado".Split(',');
        var selected = "solicitud,ciclo,fecha_solicitud,fecha_resolucion,solicitante,nombre_solicitante,email_solicitante,solicitante_id,accion,recurso,codigo_recurso,tipo_recurso,recurso_id,resultado_solicitud,politica,codigo_politica,nivel,designado,tipo_designado,designado_id,decisor,decisor_id,nombre_decisor,email_decisor,decision,fecha_decision,comentario,justificacion,observaciones,niveles_requeridos,niveles_resueltos,origen,contexto_afectado";
        var filters = new Dictionary<string, string> { ["selectedColumns"] = selected + "," + string.Join(',', retired), ["persona"] = "LEG-125" };
        var service = new ReportService(db);
        async Task<ReportPageDto> Query() => await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson: JsonSerializer.Serialize(filters)));
        var result = await Query();
        Assert.Equal(2, result.Total); Assert.Equal(33, result.Columns.Count);
        Assert.Equal("Motivo solicitud", result.Columns.Single(column => column.Key == "justificacion").Label);
        Assert.Equal("REC-HIST", result.Items[0]["codigo_recurso"]); Assert.Equal("POL-HIST", result.Items[0]["codigo_politica"]);
        Assert.Equal("Interfaz", result.Items[0]["origen"]);
        Assert.All(retired, key => Assert.DoesNotContain(key, result.Items[0].Keys));
        var context = result.Items[0]["contexto_afectado"];
        foreach (var reference in new[] { targets.Person!, targets.Account!, targets.Application!, targets.Platform!, targets.Connector!, targets.Role!, targets.Permission! })
        {
            Assert.Contains($"{reference.Name} (Código: {reference.Code} - ID: {reference.Id})", context);
        }
        Assert.Contains("Legajo: LEG-125", context);
        var content = await VerifyExportAsync(db, "JSON", filters, 2);
        using (var export = JsonDocument.Parse(content))
        {
            Assert.Equal(33, export.RootElement.GetProperty("columns").GetArrayLength());
            Assert.Equal(context, export.RootElement.GetProperty("rows")[0].GetProperty("contexto_afectado").GetString());
            foreach (var key in retired) Assert.False(export.RootElement.GetProperty("rows")[0].TryGetProperty(key, out _));
        }
        await VerifyExportAsync(db, "EXCEL", filters, 2);
        foreach (var key in new[] { "contexto_afectado", "field_contexto_afectado", "column_contexto_afectado" })
        {
            filters[key] = "Ana";
            await Assert.ThrowsAsync<ArgumentException>(() => Query());
            filters.Remove(key);
        }
        await Assert.ThrowsAsync<ArgumentException>(() => service.QueryAsync(new("APPROVAL_HISTORY", SortBy: "contexto_afectado")));
        filters["selectedColumns"] = string.Join(',', retired);
        var fallback = await Query();
        Assert.Contains(fallback.Columns, column => column.Key == "fecha_solicitud");
        Assert.DoesNotContain(fallback.Columns, column => column.Key == "solicitud");
        Assert.All(retired, key => Assert.DoesNotContain(key, fallback.Items[0].Keys));
        var fallbackContent = await VerifyExportAsync(db, "JSON", filters, 2);
        using var fallbackExport = JsonDocument.Parse(fallbackContent);
        Assert.True(fallbackExport.RootElement.GetProperty("rows")[0].TryGetProperty("fecha_solicitud", out _));
        Assert.False(fallbackExport.RootElement.GetProperty("rows")[0].TryGetProperty("solicitud", out _));
    }

    [Fact]
    public async Task PersonResourceUsesOnlyTheFrozenName()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var flow = Flow(Guid.NewGuid(), Guid.NewGuid(), "Pendiente", "Pending", 1);
        flow.ResourceType = nameof(Person);
        var frozen = JsonSerializer.Deserialize<ApprovalReportSnapshot>(flow.ReportSnapshotJson, Json)!;
        flow.ReportSnapshotJson = JsonSerializer.Serialize(frozen with
        {
            Context = frozen.Context with { Resource = "Persona histórica - LEGAJO-1" }
        }, Json);
        db.Add(flow); await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new("APPROVAL_HISTORY",
            FiltersJson: "{\"selectedColumns\":\"recurso\"}"));

        Assert.All(page.Items, item => Assert.Equal("Persona histórica", item["recurso"]));
    }

    [Theory]
    [InlineData(nameof(Person), 0)]
    [InlineData(nameof(Account), 1)]
    [InlineData(nameof(BusinessApplication), 2)]
    [InlineData(nameof(TechnicalPlatform), 3)]
    [InlineData(nameof(Connector), 4)]
    [InlineData(nameof(TechnicalRole), 5)]
    [InlineData(nameof(TechnicalPermission), 6)]
    public async Task ResourceCodeUsesOnlyTheExactFrozenResourceReference(string resourceType, int targetIndex)
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var references = Enumerable.Range(0, 7).Select(index => new ApprovalReportReference(Guid.NewGuid(), "HIST-" + index, "Nombre histórico")).ToArray();
        var flow = Flow(Guid.NewGuid(), Guid.NewGuid(), "Pendiente", "Pending", 1);
        flow.ResourceType = resourceType; flow.ResourceId = references[targetIndex].Id;
        var snapshot = JsonSerializer.Deserialize<ApprovalReportSnapshot>(flow.ReportSnapshotJson, Json)! with
        {
            Targets = new(references[0], references[1], references[2], references[3], references[4], references[5], references[6])
        };
        flow.ReportSnapshotJson = JsonSerializer.Serialize(snapshot, Json);
        db.Add(flow); await db.SaveChangesAsync();
        var service = new ReportService(db);
        async Task<string> Code(string mode = "decisiones") => Assert.Single((await service.QueryAsync(new("APPROVAL_HISTORY",
            FiltersJson: JsonSerializer.Serialize(new { detalle = mode, selectedColumns = "codigo_recurso" })))).Items)["codigo_recurso"];
        Assert.Equal(references[targetIndex].Code, await Code());
        Assert.Equal(references[targetIndex].Code, await Code("solicitudes"));
        flow.ResourceId = Guid.NewGuid(); await db.SaveChangesAsync();
        Assert.Equal("—", await Code());
        flow.ResourceId = references[targetIndex].Id; flow.ResourceType = nameof(ReportDefinition); await db.SaveChangesAsync();
        Assert.Equal("—", await Code());
        flow.ReportSnapshotJson = JsonSerializer.Serialize(snapshot with { ResourceCode = "EXPLICITO" }, Json); await db.SaveChangesAsync();
        Assert.Equal("EXPLICITO", await Code());
        var defaults = await service.QueryAsync(new("APPROVAL_HISTORY"));
        Assert.DoesNotContain(defaults.Columns, column => column.Key == "codigo_recurso");
        Assert.DoesNotContain(defaults.Columns, column => column.Key == "codigo_politica");
    }

    [Fact]
    public async Task AccessHistoryFreezesPolicyCodeByIdForBothPolicyFamilies()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var actor = await db.SysUsers.SingleAsync(x => x.Username == "exportador-reportes");
        var access = new AccessGovernancePolicy { Code = "ACC-ORIGINAL", Name = "Nombre compartido" };
        var action = new ActionGovernancePolicy { Code = "ACT-ORIGINAL", Name = "Nombre compartido" };
        db.AddRange(access, action); await db.SaveChangesAsync();
        var resource = new TechnicalRole { Code = "ROL-ORIGINAL", Name = "Rol original" };
        var task = new AccessRemediationTask { EffectiveGovernancePolicyName = "Nombre compartido", CreatedBySysUserId = actor.Id };
        var workflow = new ApprovalWorkflow { RequesterSysUserId = actor.Id };
        workflow.Levels = [new() { UserId = actor.PublicId, Label = "Etiqueta distinta" }];
        var unlinked = JsonSerializer.Deserialize<ApprovalReportSnapshot>(await ApprovalReportSnapshotFactory.ForAccessAsync(db, workflow, task, access.PublicId, resource, default), Json)!;
        Assert.Equal(string.Empty, unlinked.Requester!.Name);
        var person = new Person { EmployeeNumber = "SOL-HIST", FirstName = "Ana", LastName = "Histórica" };
        db.Add(person); await db.SaveChangesAsync();
        actor.PersonId = person.Id; actor.DisplayName = "Nombre de usuario distinto"; await db.SaveChangesAsync();
        var snapshots = new List<ApprovalReportSnapshot>();
        foreach (var (id, code) in new[] { (access.PublicId, access.Code), (action.PublicId, action.Code) })
        {
            var json = await ApprovalReportSnapshotFactory.ForAccessAsync(db, workflow, task, id, resource, default);
            var frozen = JsonSerializer.Deserialize<ApprovalReportSnapshot>(json, Json)!;
            Assert.Equal(code, frozen.PolicyCode); Assert.Equal("ROL-ORIGINAL", frozen.ResourceCode);
            Assert.Equal(actor.Username, frozen.Requester!.Username); Assert.Equal("Ana Histórica", frozen.Requester.Name);
            Assert.Equal("Ana Histórica", Assert.Single(frozen.Assignees).Name);
            Assert.Equal(actor.Username, Assert.Single(frozen.Assignees).Username);
            snapshots.Add(frozen);
        }
        access.Code = "ACC-NUEVO"; action.Code = "ACT-NUEVO"; resource.Code = "ROL-NUEVO";
        person.FirstName = "Nombre posterior"; actor.Username = "usuario-posterior";
        await db.SaveChangesAsync();
        Assert.Equal("ACC-ORIGINAL", snapshots[0].PolicyCode); Assert.Equal("ACT-ORIGINAL", snapshots[1].PolicyCode);
        Assert.All(snapshots, snapshot => Assert.Equal("ROL-ORIGINAL", snapshot.ResourceCode));
        Assert.All(snapshots, snapshot => { Assert.Equal("exportador-reportes", snapshot.Requester!.Username); Assert.Equal("Ana Histórica", snapshot.Requester.Name); });
    }

    [Fact]
    public async Task PendingRequestsKeepUnvotedLevelsDatesFiltersAndCompleteExport()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var pending = Flow(Guid.NewGuid(), Guid.NewGuid(), "Pendiente", "Pending", 3);
        var superseded = Flow(Guid.NewGuid(), Guid.NewGuid(), "Sustituida", "Superseded", 1);
        superseded.IsCurrent = false;
        var cancelled = Flow(Guid.NewGuid(), Guid.NewGuid(), "Cancelada", "Cancelled", 1);
        db.AddRange(pending, superseded, cancelled); await db.SaveChangesAsync();
        var service = new ReportService(db);
        var filters = new Dictionary<string, string> { ["resultado_solicitud"] = "Pendiente",
            ["selectedColumns"] = "ciclo,nivel,decision,decisor,fecha_decision,fecha_resolucion,justificacion,observaciones" };
        async Task<ReportPageDto> Query() => await service.QueryAsync(new("APPROVAL_HISTORY", Requested.AddDays(-1),
            Requested.AddDays(1), JsonSerializer.Serialize(filters)));
        var result = await Query();
        Assert.Equal(3, result.Total); Assert.Equal("1", result.Kpis["Pendientes"]);
        Assert.Equal("0", result.Kpis["Aprobadas"]); Assert.Equal("0", result.Kpis["Rechazadas"]);
        Assert.All(result.Items, row =>
        {
            Assert.Equal(pending.ReportCycleId.ToString(), row["ciclo"]);
            Assert.Equal("—", row["fecha_resolucion"]); Assert.Equal("—", row["fecha_decision"]);
            Assert.Equal("Sin decisión", row["decisor"]); Assert.Equal("Motivo", row["justificacion"]);
        });
        Assert.Equal("Pendiente", result.Items[0]["decision"]);
        Assert.All(result.Items.Skip(1), row => Assert.Equal("En espera de nivel anterior", row["decision"]));
        filters["decision"] = "Pendiente"; Assert.Single((await Query()).Items);
        filters["decision"] = "En espera de nivel anterior"; Assert.Equal(2, (await Query()).Total);
        filters["detalle"] = "solicitudes"; Assert.Single((await Query()).Items);
        filters.Remove("decision"); filters.Remove("detalle");
        filters["criterio_fecha"] = "resolucion"; Assert.Equal(0, (await Query()).Total);
        filters["criterio_fecha"] = "decision"; Assert.Equal(0, (await Query()).Total);
        filters.Remove("criterio_fecha"); await VerifyExportAsync(db, "JSON", filters, 3);
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToListAsync());
    }

    [Fact]
    public async Task PartiallyApprovedPoliciesRemainPendingUntilTheCurrentLevelIsDecided()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var source = Guid.NewGuid(); var cycle = Guid.NewGuid();
        var partial = Flow(source, cycle, "En revisión", "Pending", 3); partial.CurrentLevel = 2;
        var approved = Flow(source, cycle, "Resuelta", "Approved", 1);
        db.AddRange(partial, approved); await db.SaveChangesAsync();
        db.AddRange(Vote(partial, 1, "Approved"), Vote(approved, 1, "Approved")); await db.SaveChangesAsync();
        var service = new ReportService(db);
        var summary = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson:
            "{\"detalle\":\"solicitudes\",\"selectedColumns\":\"resultado_solicitud,niveles_requeridos,niveles_resueltos,fecha_resolucion\"}"));
        var request = Assert.Single(summary.Items); Assert.Equal("Pendiente", request["resultado_solicitud"]);
        Assert.Equal("4", request["niveles_requeridos"]); Assert.Equal("2", request["niveles_resueltos"]);
        Assert.Equal("—", request["fecha_resolucion"]); Assert.Equal("1", summary.Kpis["Pendientes"]);
        var detail = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson:
            "{\"decision\":\"Pendiente\",\"selectedColumns\":\"nivel,decisor,decision\"}"));
        var level = Assert.Single(detail.Items); Assert.Equal("2", level["nivel"]);
        Assert.Equal("Sin decisión", level["decisor"]); Assert.Equal("Pendiente", level["decision"]);
    }

    [Fact]
    public async Task ContextualCyclesCountDecisionsAndKeepBlockedAndSupersededHistory()
    {
        await using var db = MemoryDb();
        await SeedActorAsync(db);
        var source = Guid.NewGuid();
        var replaced = Flow(source, Guid.NewGuid(), "Definición anterior", "Superseded", 1);
        replaced.IsCurrent = false;
        replaced.ResolvedAt = Requested.AddHours(1);
        replaced.Levels = [new() { SourceId = "Targets.ApplicationTechnical", Label = "Responsables técnicos" }];
        var first = new ApprovalObligation(Guid.NewGuid(), 1, null, null, null, "Aplicación A", ["Application.Technical:1"]);
        var second = first with { Id = Guid.NewGuid(), Label = "Aplicación B", Responsibilities = ["Application.Technical:2"] };
        replaced.Resolution = new(true, [first, second]);
        var blocked = Flow(source, Guid.NewGuid(), "Definición vigente", "Pending", 1);
        blocked.Resolution = new(false, [], "Falta responsable de la Aplicación.");
        db.AddRange(replaced, blocked);
        await db.SaveChangesAsync();
        var vote = Vote(replaced, 1, "Approved");
        vote.ObligationId = first.Id;
        db.Add(vote);
        await db.SaveChangesAsync();
        var service = new ReportService(db);
        var filters = new Dictionary<string, string> { ["detalle"] = "solicitudes",
            ["selectedColumns"] = "ciclo,resultado_solicitud,niveles_requeridos,decisiones_requeridas,decisiones_aprobadas,causa_bloqueo" };
        var result = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson: JsonSerializer.Serialize(filters)));
        var previous = Assert.Single(result.Items, row => row["ciclo"] == replaced.ReportCycleId.ToString());
        Assert.Equal("Sustituida", previous["resultado_solicitud"]);
        Assert.Equal("1", previous["niveles_requeridos"]);
        Assert.Equal("2", previous["decisiones_requeridas"]);
        Assert.Equal("1", previous["decisiones_aprobadas"]);
        var current = Assert.Single(result.Items, row => row["ciclo"] == blocked.ReportCycleId.ToString());
        Assert.Equal("Aprobación bloqueada", current["resultado_solicitud"]);
        Assert.Equal("—", current["decisiones_requeridas"]);
        Assert.Equal(blocked.Resolution.BlockReason, current["causa_bloqueo"]);
        await VerifyExportAsync(db, "JSON", filters, 2);
    }

    [Fact]
    public async Task WorkerCsvExportsMoreThanFiveThousandRowsWithTheExistingPipeline()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var flows = Enumerable.Range(0, 5005).Select(_ => Flow(Guid.NewGuid(), Guid.NewGuid(), "Simple", "Approved", 1)).ToList();
        db.AddRange(flows); await db.SaveChangesAsync();
        db.AddRange(flows.Select(x => Vote(x, 1, "Approved"))); await db.SaveChangesAsync();
        var filters = new Dictionary<string, string> { ["selectedColumns"] = "solicitud,decisor", ["sortBy"] = "solicitud", ["sortDir"] = "asc" };
        var preview = await new ReportService(db).QueryAsync(new("APPROVAL_HISTORY", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        Assert.Equal(5005, preview.Total); Assert.Equal(25, preview.Items.Count); Assert.Equal("5005", preview.Kpis["Aprobadas"]);
        var csv = await VerifyExportAsync(db, "CSV", filters, 5005);
        // Los usuarios se presentan en dos líneas dentro de una celda CSV entrecomillada;
        // los saltos internos no son separadores de registros.
        Assert.StartsWith("\"ID de solicitud\";\"Usuario que decidió\"", csv, StringComparison.Ordinal);
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(new StringReader(csv));
        parser.SetDelimiters(";");
        parser.HasFieldsEnclosedInQuotes = true;
        var records = new List<string[]>();
        while (!parser.EndOfData)
            records.Add(parser.ReadFields() ?? throw new InvalidOperationException("El CSV contiene un registro vacío inesperado."));
        Assert.Equal(5006, records.Count);
        Assert.All(records, record => Assert.Equal(2, record.Length));
        Assert.Equal(preview.Items[0]["solicitud"], records[1][0]);
        Assert.Equal(preview.Items[0]["decisor"], records[1][1]);
        Assert.Contains(preview.Items[0]["solicitud"], csv, StringComparison.Ordinal);
        foreach (var flow in flows) Assert.Contains(flow.SourceId.ToString(), csv);
    }

    [Fact]
    public async Task MissingHistoryIsExplicitAndMalformedHistoryDoesNotSilentlyDisappear()
    {
        await using var db = MemoryDb(); await SeedActorAsync(db);
        var flow = Flow(Guid.NewGuid(), Guid.NewGuid(), "", "Approved", 1); flow.ReportSnapshotJson = "{}";
        db.Add(flow); await db.SaveChangesAsync(); db.Add(Vote(flow, 1, "Approved")); await db.SaveChangesAsync();
        var service = new ReportService(db);
        var result = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson: "{\"selectedColumns\":\"solicitante,recurso\"}"));
        Assert.Equal("Sin solicitante identificado", Assert.Single(result.Items)["solicitante"]);
        Assert.Equal("Recurso sin descripción histórica", result.Items[0]["recurso"]);
        Assert.DoesNotContain("reportSnapshotJson", JsonSerializer.Serialize(flow, Json));
        flow.ReportSnapshotJson = "{dato inválido"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueryAsync(new("APPROVAL_HISTORY")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevokedReportSourcePreventsTheWorkerFromPublishingTheArtifact(bool duringGeneration)
    {
        await using var db = MemoryDb();
        await SeedActorAsync(db);
        var user = await db.SysUsers.SingleAsync();
        var grant = await db.SysRoleResourcePermissions.SingleAsync(grant => grant.PermissionKey == ChangeTaskPermissions.Read);
        var run = new ReportRun
        {
            RunNumber = "PRUEBA-AUTORIZACION-REPORTE",
            ReportCode = "APPROVAL_HISTORY",
            Format = "CSV",
            Status = "Pending",
            ExportRequestId = Guid.NewGuid(),
            ExportQueueItemPublicId = Guid.NewGuid(),
            ExportRequestedBySysUserPublicId = user.PublicId
        };
        db.Add(run);
        await db.SaveChangesAsync();
        var store = new CapturingStore();
        var service = new ReportService(db, artifactStore: store);

        async Task RevokeAsync(CancellationToken ct)
        {
            db.Remove(grant);
            await db.SaveChangesAsync(ct);
        }

        if (!duringGeneration) await RevokeAsync(default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GenerateExportAsync(
            run.PublicId, run.ExportQueueItemPublicId!.Value, ct =>
                duringGeneration && store.Content.Length > 0 ? RevokeAsync(ct) : Task.CompletedTask));
        Assert.Equal("Failed", run.Status);
        Assert.Empty(run.Content);
        Assert.Equal(duringGeneration, store.Content.Length > 0);
        Assert.Equal(duringGeneration ? $"artifact:{run.PublicId:N}" : null, store.DeletedReference);
    }

    private static SataxisDbContext MemoryDb() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("aprobaciones-" + Guid.NewGuid()).Options);
    private static async Task SeedActorAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "exportador-reportes", IsActive = true, DisplayName = "Operador", Email = "operador@ejemplo.test" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(user, role, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        db.AddInitialRoleGrants(role);
        await db.SaveChangesAsync(); db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
    }
    private static ApprovalWorkflow Flow(Guid source, Guid cycle, string policy, string status, int count) => new()
    {
        SourceType = "Model", SourceId = source, ReportCycleId = cycle, OperationType = policy, Status = status,
        Levels = Enumerable.Range(1, count).Select(level => new ApprovalLevelDefinition { UserId = Guid.NewGuid(), Label = "Designado " + level }).ToList(),
        ReportSnapshotJson = JsonSerializer.Serialize(new ApprovalReportSnapshot(1, Requested, Requested.AddHours(1),
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "solicitante-histórico", "Solicitante histórico", "original@ejemplo.test"),
            policy, "Interfaz", "correlación", "Modificar", new("Modificar", "Recurso histórico", "solicitante-histórico", "Motivo", "Observación", [new("Nombre", "Anterior", "Nuevo")]),
            new(new(Guid.NewGuid(), "LEGAJO-1", "Persona histórica"), null, null, null, null, null, null)), Json)
    };
    private static ApprovalWorkflowDecision Vote(ApprovalWorkflow flow, int level, string decision) => new()
    {
        ApprovalWorkflowId = flow.Id, Level = level, SysUserId = 100 + level, Username = "decisor-" + level,
        UserPublicId = Guid.NewGuid(), UserDisplayName = "Nombre decisor " + level, UserEmail = $"decisor{level}@ejemplo.test",
        Decision = decision, DecidedAt = Requested.AddHours(1 + level), Comment = "Comentario íntegro " + level
    };

    private static async Task VerifyFrozenCaptureAndReopeningAsync(SataxisDbContext db)
    {
        var user = await db.SysUsers.SingleAsync(x => x.Username == "exportador-reportes");
        var person = new Person { EmployeeNumber = "FROZEN", FirstName = "Nombre", LastName = "Original", EmploymentStatus = "Active" };
        var policy = new ActionGovernancePolicy { Code = "POL-BAJA", Name = "Política original", EntityType = nameof(Person),
            OperationType = "Delete", Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = user.PublicId }] };
        db.AddRange(person, policy); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person), EntityId = person.Id, OperationType = "Delete", RequestedBySysUserId = user.Id,
            Status = ExecutionQueueStatuses.Paused, PayloadJson = JsonSerializer.Serialize(new
            { requiredApprovalCount = 1, approvalLevels = new[] { new { userId = user.PublicId } }, allowRequesterSelfApproval = true,
                actionGovernancePolicyId = policy.PublicId, actionGovernancePolicyName = policy.Name }) };
        db.Add(queue); await db.SaveChangesAsync();
        var original = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == queue.PublicId);
        var frozen = JsonSerializer.Deserialize<ApprovalReportSnapshot>(original.ReportSnapshotJson, Json)!;
        Assert.Equal("Nombre Original", frozen.Targets!.Person!.Name); Assert.Equal(user.PublicId, frozen.Requester!.Id);
        Assert.Equal("FROZEN", frozen.ResourceCode); Assert.Equal("POL-BAJA", frozen.PolicyCode);
        db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = queue.Id, EntityType = nameof(Person), EntityId = person.Id,
            BeforeJson = "{\"firstName\":\"Nombre\",\"credentials\":\"MARCADOR_PROTEGIDO\"}",
            AfterJson = "{\"firstName\":\"Nuevo\",\"credentials\":\"MARCADOR_NUEVO\"}" });
        await db.SaveChangesAsync();
        frozen = JsonSerializer.Deserialize<ApprovalReportSnapshot>(original.ReportSnapshotJson, Json)!;
        Assert.Contains(frozen.Context.Changes, x => x.Field == "Nombres" && x.Before == "Nombre" && x.After == "Nuevo");
        Assert.DoesNotContain("MARCADOR_PROTEGIDO", original.ReportSnapshotJson); Assert.DoesNotContain("MARCADOR_NUEVO", original.ReportSnapshotJson);
        person.FirstName = "Otro"; person.EmployeeNumber = "CAMBIO"; policy.Code = "POL-CAMBIO";
        user.DisplayName = "Nombre posterior"; await db.SaveChangesAsync();
        Assert.Equal("Nombre Original", JsonSerializer.Deserialize<ApprovalReportSnapshot>(original.ReportSnapshotJson, Json)!.Targets!.Person!.Name);
        frozen = JsonSerializer.Deserialize<ApprovalReportSnapshot>(original.ReportSnapshotJson, Json)!;
        Assert.Equal("FROZEN", frozen.ResourceCode); Assert.Equal("POL-BAJA", frozen.PolicyCode);
        await ApprovalWorkflowPersistence.SupersedeAsync(db, "Model", queue.PublicId, default);
        queue.ProgressMessage = "Reapertura de la misma propuesta"; await db.SaveChangesAsync();
        var current = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == queue.PublicId && x.IsCurrent);
        Assert.NotEqual(original.ReportCycleId, current.ReportCycleId); Assert.False(original.IsCurrent);
        await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId, new Actor(user), true, "Aprobado", default, current.PublicId, 1);
        await db.SaveChangesAsync();
        var vote = await db.ApprovalWorkflowDecisions.SingleAsync(x => x.ApprovalWorkflowId == current.Id);
        Assert.Equal(user.PublicId, vote.UserPublicId); Assert.Equal(string.Empty, vote.UserDisplayName); Assert.Equal(user.Email, vote.UserEmail);
        user.DisplayName = "Nombre posterior al voto"; await db.SaveChangesAsync();
        Assert.Equal(string.Empty, vote.UserDisplayName);
    }

    private static async Task<string> VerifyExportAsync(SataxisDbContext db, string format, Dictionary<string, string> filters, int expectedRows)
    {
        var user = await db.SysUsers.SingleAsync(x => x.Username == "exportador-reportes");
        var run = new ReportRun { RunNumber = "APR-" + Guid.NewGuid().ToString("N"), ReportCode = "APPROVAL_HISTORY", Format = format,
            Status = "Pending", ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = Guid.NewGuid(),
            ExportRequestedBySysUserPublicId = user.PublicId, FiltersJson = JsonSerializer.Serialize(filters) };
        db.Add(run); await db.SaveChangesAsync();
        var store = new CapturingStore(); var service = new ReportService(db, artifactStore: store);
        await service.GenerateExportAsync(run.PublicId, run.ExportQueueItemPublicId!.Value, _ => Task.CompletedTask);
        Assert.Equal("Completed", run.Status); Assert.NotEmpty(store.Content);
        if (format == "EXCEL")
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            using var stream = new MemoryStream(Convert.FromBase64String(store.Content["base64:".Length..]));
            using var reader = ExcelDataReader.ExcelReaderFactory.CreateReader(stream);
            var found = 0;
            do
            {
                if (reader.Name != "Resultados") continue;
                reader.Read(); while (reader.Read()) found++;
            } while (reader.NextResult());
            Assert.Equal(expectedRows, found);
        }
        if (format == "JSON")
        {
            using var document = JsonDocument.Parse(store.Content); Assert.Equal(expectedRows, document.RootElement.GetProperty("rows").GetArrayLength());
        }
        return store.Content;
    }
    private sealed class CapturingStore : IReportArtifactStore
    {
        public string? DeletedReference { get; private set; }
        public Task DeleteAsync(string reference, CancellationToken ct = default)
        {
            DeletedReference = reference;
            return Task.CompletedTask;
        }
        public string Content { get; private set; } = "";
        // Sólo la prueba captura bytes en memoria; el almacén de producción escribe al archivo.
        public async Task<string> WriteAsync(Guid reportId, string format, Func<Stream, CancellationToken, Task> write,
            CancellationToken cancellationToken = default)
        {
            using var output = new MemoryStream();
            await write(output, cancellationToken);
            Content = format == "EXCEL" ? "base64:" + Convert.ToBase64String(output.ToArray())
                : System.Text.Encoding.UTF8.GetString(output.ToArray());
            return $"artifact:{reportId:N}";
        }
        public Task<string> WriteAsync(Guid reportId, string format, string content, CancellationToken cancellationToken = default)
        { Content = content; return Task.FromResult($"artifact:{reportId:N}"); }
        public Task<Stream?> OpenReadAsync(string reference, CancellationToken cancellationToken = default) => Task.FromResult<Stream?>(null);
    }
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba";
        public string CorrelationId => "Prueba";
        public string RequestPath => "/prueba";
        public string HttpMethod => "POST";
    }
    private sealed class PayloadReadGuard : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // El reporte necesita los estados de cola/remediación, pero nunca sus payloads
            // masivos ni los catálogos actuales para reconstruir la historia de aprobación.
            foreach (var forbidden in new[] { "[PayloadJson]", "[ResultJson]", "[ScopeSnapshotJson]", "[BeforeJson]", "[AfterJson]", "[PdfSnapshotJson]", "[ActionGovernancePolicy]", "[AccessGovernancePolicy]" })
                Assert.DoesNotContain(forbidden, command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
