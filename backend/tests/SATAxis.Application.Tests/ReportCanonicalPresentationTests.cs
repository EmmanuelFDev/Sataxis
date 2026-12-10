using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportCanonicalPresentationTests
{
    [Theory]
    [InlineData("comparacion_accesos", "Missing", "faltante,mixta")]
    [InlineData("comparacion_accesos", "Faltante", "faltante,mixta")]
    [InlineData("comparacion_accesos", "NotEvaluable", "desconocida,sin-evidencia")]
    [InlineData("comparacion_accesos", "Excess", "excedente,mixta")]
    [InlineData("estado_evidencia", "Missing", "sin-evidencia")]
    [InlineData("estado_evidencia", "Incomplete", "desconocida")]
    public void SemanticReportFiltersUseOnlyTheirColumnDomain(string column, string value, string expectedAccounts)
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["cuenta"] = "faltante", ["comparacion_accesos"] = "Faltantes", ["estado_evidencia"] = "Disponible" },
            new() { ["cuenta"] = "desconocida", ["comparacion_accesos"] = "Sin evidencia suficiente", ["estado_evidencia"] = "Incompleta" },
            new() { ["cuenta"] = "excedente", ["comparacion_accesos"] = "Excedentes", ["estado_evidencia"] = "Disponible" },
            new() { ["cuenta"] = "mixta", ["comparacion_accesos"] = "Faltantes y excedentes", ["estado_evidencia"] = "Disponible" },
            new() { ["cuenta"] = "sin-evidencia", ["comparacion_accesos"] = "Sin evidencia suficiente", ["estado_evidencia"] = "Sin evidencia" },
        };
        var method = typeof(ReportService).GetMethod("ApplyReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var code in new[] { "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
        foreach (var prefix in new[] { "", "field_", "column_" })
        {
            var filters = new Dictionary<string, string> { [prefix + column] = value };
            var filtered = Assert.IsType<List<Dictionary<string, string>>>(method.Invoke(null, [rows, filters, code]));
            Assert.Equal(expectedAccounts.Split(','), filtered.Select(row => row["cuenta"]));
        }
    }

    [Theory]
    [InlineData("ORG_STRUCTURE", "estado", "Active", "activo")]
    [InlineData("ORG_STRUCTURE", "estado", "Inactive", "inactivo")]
    [InlineData("ORG_PERSONNEL_BY_POSITION", "estado_laboral", "Active", "activo")]
    [InlineData("CERT_DEVIATIONS", "estado", "Pending", "pendiente")]
    [InlineData("APPROVAL_HISTORY", "resultado_solicitud", "Pendiente", "activo")]
    public void CatalogFiltersRequireTheWholeValue(string code, string column, string selected, string expected)
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["nombre"] = "activo", ["estado"] = "Activo", ["estado_laboral"] = "Activo", ["resultado_solicitud"] = "Pendiente" },
            new() { ["nombre"] = "inactivo", ["estado"] = "Inactivo", ["estado_laboral"] = "Inactivo", ["resultado_solicitud"] = "Pendiente de aprobación" },
            new() { ["nombre"] = "pendiente", ["estado"] = "Pendiente", ["estado_laboral"] = "Baja", ["resultado_solicitud"] = "Aprobada" },
            new() { ["nombre"] = "pendiente de aprobación", ["estado"] = "Pendiente de aprobación", ["estado_laboral"] = "Baja", ["resultado_solicitud"] = "Rechazada" },
        };
        var method = typeof(ReportService).GetMethod("ApplyReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var prefix in new[] { "", "field_", "column_" })
        {
            var filtered = Assert.IsType<List<Dictionary<string, string>>>(method.Invoke(null,
                [rows, new Dictionary<string, string> { [prefix + column] = selected }, code]));
            Assert.Equal(new[] { expected }, filtered.Select(row => row["nombre"]));
        }
    }

    [Fact]
    public void ReportStatusAndKpisDoNotTreatInactiveAsActive()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["nombre"] = "Activo", ["estado"] = "Activo", ["tipo"] = "Empresa" },
            new() { ["nombre"] = "Inactivo", ["estado"] = "Inactivo", ["tipo"] = "Unidad" }
        };
        var filter = typeof(ReportService).GetMethod("ApplyReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        var active = Assert.IsType<List<Dictionary<string, string>>>(filter.Invoke(null,
            [rows, new Dictionary<string, string> { ["estado"] = "Active" }, "ORG_STRUCTURE"]));
        Assert.Single(active);
        Assert.Equal("Activo", active[0]["nombre"]);
        var kpis = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(kpis.Invoke(null, ["ORG_STRUCTURE", rows]));
        Assert.Equal("1", result["Activos"]);
    }

    [Fact]
    public void NamedOrganizationFilterDoesNotIncludeAnotherUnitWithTheSamePrefix()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["unidad_organizativa"] = "Sucursal 1" },
            new() { ["unidad_organizativa"] = "Sucursal 10" }
        };
        var method = typeof(ReportService).GetMethod("ApplyReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        var filtered = Assert.IsType<List<Dictionary<string, string>>>(method.Invoke(null,
            [rows, new Dictionary<string, string> { ["unidad_organizativa"] = "Sucursal 1" }, "ORG_PERSONNEL_BY_POSITION"]));
        Assert.Single(filtered);
        Assert.Equal("Sucursal 1", filtered[0]["unidad_organizativa"]);
        var columnFiltered = Assert.IsType<List<Dictionary<string, string>>>(method.Invoke(null,
            [rows, new Dictionary<string, string> { ["column_unidad_organizativa"] = "Sucursal 1" }, "ORG_PERSONNEL_BY_POSITION"]));
        Assert.Single(columnFiltered);
    }

    [Fact]
    public void EntitySelectionUsesTheFullPublicId()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["__organization_unit_id"] = firstId.ToString() },
            new() { ["__organization_unit_id"] = secondId.ToString() }
        };
        var method = typeof(ReportService).GetMethod("ApplyEntityIdFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        var filtered = Assert.IsType<List<Dictionary<string, string>>>(method.Invoke(null,
            [rows, new Dictionary<string, string> { ["organization_unit_public_id"] = firstId.ToString() },
                new[] { ("organization_unit_public_id", "__organization_unit_id") }]));
        Assert.Single(filtered);
        Assert.Equal(firstId.ToString(), filtered[0]["__organization_unit_id"]);
    }

    [Fact]
    public void ColumnDateRangeIncludesBothDatesAndSupportsOpenBounds()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["modificado"] = "2026-11-01 00:00:00 -03:00" },
            new() { ["modificado"] = "2026-11-09 23:59:59 -03:00" },
            new() { ["modificado"] = "2026-11-10 00:00:00 -03:00" }
        };
        var method = typeof(ReportService).GetMethod("ApplyReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        List<Dictionary<string, string>> Filter(string dateRange) =>
            Assert.IsType<List<Dictionary<string, string>>>(method.Invoke(null,
                [rows, new Dictionary<string, string> { ["column_modificado"] = dateRange }, "ORG_STRUCTURE"]));
        Assert.Equal(2, Filter("2026-11-01..2026-11-09").Count);
        Assert.Equal(2, Filter("..2026-11-09").Count);
        Assert.Equal(2, Filter("2026-11-09..").Count);
    }

    [Fact]
    public void PersonnelKpisCountDistinctPositionAndLaborRoleIds()
    {
        var position1 = Guid.NewGuid();
        var position2 = Guid.NewGuid();
        var role = Guid.NewGuid();
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["estado_laboral"] = "Activo", ["__position_ids"] = $"{position1},{position2}",
                ["__labor_role_ids"] = role.ToString() },
            new() { ["estado_laboral"] = "Inactivo", ["__position_ids"] = position2.ToString(),
                ["__labor_role_ids"] = role.ToString() }
        };
        var method = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.NonPublic | BindingFlags.Static)!;
        var kpis = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(method.Invoke(null,
            ["ORG_PERSONNEL_BY_POSITION", rows]));
        Assert.Equal("1", kpis["Activas"]);
        Assert.Equal("2", kpis["Posiciones"]);
        Assert.Equal("1", kpis["Roles laborales"]);
    }

    [Fact]
    public void InvalidPublicIdFilterCannotExpandTheReportScope()
    {
        var method = typeof(ReportService).GetMethod("TryGuidFilter", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var key in new[] { "person_public_id", "technical_platform_public_id", "applicationId", "runId" })
        {
            var error = Assert.Throws<TargetInvocationException>(() => method.Invoke(null,
                [new Dictionary<string, string> { [key] = "identificador-invalido" }, new[] { key }]));
            Assert.IsType<ArgumentException>(error.InnerException);
        }
        var conflicting = Assert.Throws<TargetInvocationException>(() => method.Invoke(null,
            [new Dictionary<string, string>
            {
                ["campaignId"] = Guid.NewGuid().ToString(),
                ["certificationCampaignId"] = Guid.NewGuid().ToString()
            }, new[] { "campaignId", "certificationCampaignId" }]));
        Assert.IsType<ArgumentException>(conflicting.InnerException);
    }

    [Fact]
    public void EntityIdFilterCannotBeSilentlyIgnoredByAnotherReport()
    {
        var method = typeof(ReportService).GetMethod("ValidateScopedReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        var error = Assert.Throws<TargetInvocationException>(() => method.Invoke(null,
            ["ORG_STRUCTURE", new Dictionary<string, string> { ["person_public_id"] = Guid.NewGuid().ToString() }]));
        Assert.IsType<ArgumentException>(error.InnerException);
        var platformError = Assert.Throws<TargetInvocationException>(() => method.Invoke(null,
            ["PLATFORM_CHANGE_EVIDENCE", new Dictionary<string, string> { ["column_fecha"] = "2026-11-09" }]));
        Assert.IsType<ArgumentException>(platformError.InnerException);
    }

    [Fact]
    public void CampaignQuickSearchUsesNameWhileCampaignIdKeepsExactScope()
    {
        var campaignId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var filters = new Dictionary<string, string> { ["campaign"] = "Cajeros" };
        var validate = typeof(ReportService).GetMethod("ValidateScopedReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        validate.Invoke(null, ["CERT_CAMPAIGN_RESULTS", filters]);
        var apply = typeof(ReportService).GetMethod("ApplyReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["campaña"] = "Certificación de Cajeros", ["campaignId"] = campaignId.ToString() },
            new() { ["campaña"] = "Certificación de Tesorería", ["campaignId"] = otherId.ToString() }
        };
        var found = Assert.IsType<List<Dictionary<string, string>>>(apply.Invoke(null,
            [rows, filters, "CERT_CAMPAIGN_RESULTS"]));
        Assert.Same(rows[0], Assert.Single(found));
        var idFilter = new Dictionary<string, string> { ["campaignId"] = campaignId.ToString() };
        validate.Invoke(null, ["CERT_CAMPAIGN_RESULTS", idFilter]);
        var idResult = Assert.IsType<List<Dictionary<string, string>>>(apply.Invoke(null,
            [rows, idFilter, "CERT_CAMPAIGN_RESULTS"]));
        Assert.Equal(2, idResult.Count); // El ID se aplica antes, en el constructor de filas.
        var invalidId = Assert.Throws<TargetInvocationException>(() => validate.Invoke(null,
            ["CERT_CAMPAIGN_RESULTS", new Dictionary<string, string> { ["campaignId"] = "Cajeros" }]));
        Assert.IsType<ArgumentException>(invalidId.InnerException);
    }

    [Theory]
    [InlineData("{\"estado\":")]
    [InlineData("[]")]
    public void InvalidFilterJsonCannotGenerateAnUnfilteredReport(string json)
    {
        var method = typeof(ReportService).GetMethod("ParseReportFilters", BindingFlags.NonPublic | BindingFlags.Static)!;
        var error = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, [json]));
        Assert.IsType<ArgumentException>(error.InnerException);
    }

    [Fact]
    public async Task ApprovalReportUsesItsOwnTitleAndExportSummary()
    {
        await using var db = CreateDbContext();
        var service = new ReportService(db, new FixedTimeZoneProvider());
        var page = await service.QueryAsync(new("APPROVAL_HISTORY"));
        Assert.Equal("Solicitudes de aprobación", page.Title);
        var custom = await service.QueryAsync(new("APPROVAL_HISTORY", FiltersJson: "{\"customReportName\":\"Aprobaciones de Auditoría\"}"));
        Assert.Equal("Aprobaciones de Auditoría", custom.Title);
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["solicitud"] = "Solicitud de prueba", ["solicitante"] = "operador\nPersona histórica" }
        };
        foreach (var format in new[] { "HTML", "PDF" })
        {
            var content = System.Net.WebUtility.HtmlDecode(BuildContent("APPROVAL_HISTORY", format, rows, ["solicitud", "solicitante"]));
            Assert.Contains("Historial de solicitudes de aprobación", content, StringComparison.Ordinal);
            Assert.Contains("usuarios y grupos designados", content, StringComparison.Ordinal);
            Assert.Contains("operador<br>Persona histórica", content, StringComparison.Ordinal);
            Assert.DoesNotContain("Reporte real de accesos e identidades", content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryExportKeepsTheCanonicalDetectionColumnLabels()
    {
        var row = new Dictionary<string, string>
        {
            ["detectado"] = "2026-11-03T15:00:00Z", ["evidencia_fecha"] = "2026-11-03T14:55:00Z",
            ["resultado_comparacion"] = "Missing"
        };
        var columns = new[] { "detectado", "evidencia_fecha", "resultado_comparacion" };
        using var json = JsonDocument.Parse(BuildContent("CERT_DEVIATIONS", "JSON", [row], columns));
        var labels = json.RootElement.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("label").GetString()!).ToArray();
        var csv = BuildContent("CERT_DEVIATIONS", "CSV", [row], columns);
        Assert.StartsWith(string.Join(';', labels.Select(x => $"\"{x}\"")), csv, StringComparison.Ordinal);
        foreach (var format in new[] { "TXT", "HTML", "PDF" })
        {
            var content = System.Net.WebUtility.HtmlDecode(BuildContent("CERT_DEVIATIONS", format, [row], columns));
            foreach (var label in labels) Assert.Contains(format == "TXT" ? label + ":" : $"<th>{label}</th>", content, StringComparison.Ordinal);
        }
        var excel = BuildContent("CERT_DEVIATIONS", "EXCEL", [row], columns);
        using var stream = new MemoryStream(Convert.FromBase64String(excel["base64:".Length..]));
        using var archive = new ZipArchive(stream);
        using var worksheet = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var sheet = XDocument.Load(worksheet);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(new[] { "Fecha de detección (Prueba UTC-3)", "Fecha de evidencia (Prueba UTC-3)", "Resultado de comparación" },
            sheet.Descendants(ns + "row").First().Elements(ns + "c").Select(x => x.Value));
    }

    [Fact]
    public void HtmlKeepsTheErrorDiagnosisOutsideTheVisibleColumnSelection()
    {
        var row = new Dictionary<string, string>
        {
            ["fecha"] = "2026-11-03T15:00:00Z", ["usuario"] = "operador\nPersona del operador",
            ["resultado"] = "Failed", ["error_code"] = "ERROR_PRUEBA",
            ["mensaje"] = "Mensaje del diagnóstico", ["detalle_error"] = "Detalle del diagnóstico",
            ["detalle_tecnico"] = "Evidencia técnica", ["correlacion_tecnica"] = "CORRELACION_PRUEBA"
        };
        var html = System.Net.WebUtility.HtmlDecode(BuildContent("AUD_ACTIVITY", "HTML", [row], ["fecha", "usuario"]));
        Assert.Contains("Ver diagnóstico del error", html, StringComparison.Ordinal);
        foreach (var text in new[] { "ERROR_PRUEBA", "Mensaje del diagnóstico", "Detalle del diagnóstico", "Evidencia técnica", "CORRELACION_PRUEBA" })
            Assert.Contains(text, html, StringComparison.Ordinal);
        Assert.Contains("operador<br>Persona del operador", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>Código de error</th>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CertificationHtmlAndPdfOmitTheHierarchyAndKeepTheSelectedTable()
    {
        var row = new Dictionary<string, string>
        {
            ["tipo_fila"] = "Acceso evaluado", ["plataforma_tecnica"] = "Plataforma histórica",
            ["aplicacion"] = "Aplicación histórica", ["unidad_organizativa"] = "Unidad histórica",
            ["posiciones_laborales"] = "Posición histórica", ["roles_laborales"] = "Rol laboral histórico",
            ["persona"] = "Persona histórica", ["legajo"] = "HIST-1", ["resultado"] = "Missing"
        };
        foreach (var format in new[] { "HTML", "PDF" })
        {
            var html = System.Net.WebUtility.HtmlDecode(BuildContent("CERT_CAMPAIGN_RESULTS", format, [row], ["persona"]));
            Assert.Contains("<th>Identidad</th>", html, StringComparison.Ordinal);
            Assert.Contains("<td>Persona histórica</td>", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Detalle jerárquico", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<section class='reportHierarchy'>", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<th>Plataforma Técnica</th>", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EmptyDetectionReportsKeepTheirCanonicalAvailableColumns()
    {
        await using var db = CreateDbContext();
        var page = await new ReportService(db, new FixedTimeZoneProvider()).QueryAsync(new("CERT_DEVIATIONS"));
        Assert.Empty(page.Items);
        Assert.Contains(page.AvailableColumns, x => x.Key == "detectado" && x.Label == "Fecha de detección" && x.ValueKind == ReportValueKind.DateTime);
        Assert.Contains(page.AvailableColumns, x => x.Key == "deteccion" && x.Label == "ID de detección");
        Assert.DoesNotContain(page.AvailableColumns, x => x.Key.StartsWith("__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PaginationAndEveryExportUseTheSameCanonicalTexts()
    {
        var row = new Dictionary<string, string>
        {
            ["fecha"] = "2026-10-30T15:00:00Z",
            ["accion"] = "LoginSucceeded",
            ["resultado"] = "Succeeded"
        };
        var columns = new[] { "fecha", "accion", "resultado" };

        await using (var queryDb = CreateDbContext())
        {
            queryDb.AuditLogs.Add(new AuditLog
            {
                Timestamp = DateTimeOffset.Parse("2026-10-30T15:00:00Z"),
                Username = "usuario-prueba",
                Action = "LoginSucceeded",
                Result = "Succeeded"
            });
            await queryDb.SaveChangesAsync();
            var page = await new ReportService(queryDb, new FixedTimeZoneProvider()).QueryAsync(new ReportQueryRequest(
                "AUD_LOGIN",
                FiltersJson: "{\"selectedColumns\":\"fecha,accion,resultado\"}"));
            var pagedRow = Assert.Single(page.Items);
            Assert.Equal("2026-10-30 12:00:00 -03:00", pagedRow["fecha"]);
            Assert.Equal("Inicio de sesión correcto", pagedRow["accion"]);
            Assert.Equal("Correcto", pagedRow["resultado"]);
        }

        var json = BuildContent("AUD_LOGIN", "JSON", [row], columns);
        using var document = JsonDocument.Parse(json);
        var jsonRow = document.RootElement.GetProperty("rows")[0];
        Assert.Equal("2026-10-30 12:00:00 -03:00", jsonRow.GetProperty("fecha").GetString());
        Assert.Equal("Inicio de sesión correcto", jsonRow.GetProperty("accion").GetString());
        Assert.Equal("Correcto", jsonRow.GetProperty("resultado").GetString());
        Assert.Equal("DateTime", document.RootElement.GetProperty("columns")[0].GetProperty("valueKind").GetString());
        Assert.Equal("AuditAction", document.RootElement.GetProperty("columns")[1].GetProperty("valueDomain").GetString());

        foreach (var format in new[] { "CSV", "TXT", "HTML" })
        {
            var content = BuildContent("AUD_LOGIN", format, [row], columns);
            Assert.Contains("2026-10-30 12:00:00 -03:00", content, StringComparison.Ordinal);
            Assert.Contains("Inicio de sesión correcto", content, StringComparison.Ordinal);
            Assert.Contains("Correcto", content, StringComparison.Ordinal);
        }

        var excel = BuildContent("AUD_LOGIN", "EXCEL", [row], columns);
        using var stream = new MemoryStream(Convert.FromBase64String(excel["base64:".Length..]));
        using var archive = new ZipArchive(stream);
        using var worksheet = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var sheet = XDocument.Load(worksheet);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = sheet.Descendants(ns + "c").ToDictionary(cell => (string)cell.Attribute("r")!);
        Assert.Equal("Inicio de sesión correcto", cells["B2"].Value);
        Assert.Equal("Correcto", cells["C2"].Value);
        var localDate = DateTime.FromOADate(double.Parse(cells["A2"].Element(ns + "v")!.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(new DateTime(2026, 10, 30, 12, 0, 0), localDate);
    }

    [Fact]
    public void ListsUseCommasAndContextualEmptyValuesWithoutChangingFunctionalResults()
    {
        var access = BuildContent(
            "ACCESS_BY_PERSON",
            "JSON",
            [new Dictionary<string, string>
            {
                ["roles_esperados"] = "Rol A\u001FRol B\u001FRol A",
                ["permisos_observados"] = "—",
                ["privilegiada"] = "false"
            }],
            ["roles_esperados", "permisos_observados", "privilegiada"]);
        using var accessDocument = JsonDocument.Parse(access);
        var accessRow = accessDocument.RootElement.GetProperty("rows")[0];
        Assert.Equal("Rol A, Rol B", accessRow.GetProperty("roles_esperados").GetString());
        Assert.Equal("—", accessRow.GetProperty("permisos_observados").GetString());
        Assert.Equal("Sin privilegio", accessRow.GetProperty("privilegiada").GetString());

        var evidence = BuildContent(
            "PLATFORM_CHANGE_EVIDENCE",
            "JSON",
            [new Dictionary<string, string> { ["resultado"] = "La plataforma devolvió 17 objetos procesados" }],
            ["resultado"]);
        using var evidenceDocument = JsonDocument.Parse(evidence);
        Assert.Equal(
            "La plataforma devolvió 17 objetos procesados",
            evidenceDocument.RootElement.GetProperty("rows")[0].GetProperty("resultado").GetString());
    }

    [Fact]
    public void PlatformEvidenceKpisUseTheProviderFieldAndDoNotInventTechnicalPlatforms()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new()
            {
                ["persona"] = "Ignacio Rojas",
                ["cuenta"] = "irojas_pr1",
                ["plataforma"] = "Active Directory (LDAP)"
            }
        };
        var method = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var kpis = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(
            method.Invoke(null, ["PLATFORM_CHANGE_EVIDENCE", rows]));

        Assert.Equal("1", kpis["Proveedores técnicos"]);
        Assert.Equal("1", kpis["Operaciones"]);
        Assert.DoesNotContain("Plataformas Técnicas", kpis.Keys);
        Assert.DoesNotContain("Privilegiadas", kpis.Keys);
    }

    [Theory]
    [InlineData("operacion", "RollbackVerification", "Verificar reversión")]
    [InlineData("estado", "DryRunCompleted", "Simulación completada")]
    [InlineData("estado", "VerificationFailed", "Verificación fallida")]
    public void PlatformEvidencePresentsEveryPersistedClosedValue(
        string column,
        string rawValue,
        string expected
    )
    {
        var content = BuildContent(
            "PLATFORM_CHANGE_EVIDENCE",
            "JSON",
            [new Dictionary<string, string> { [column] = rawValue }],
            [column]);
        using var document = JsonDocument.Parse(content);

        Assert.Equal(expected, document.RootElement.GetProperty("rows")[0].GetProperty(column).GetString());
    }

    [Fact]
    public void UnknownClosedDomainValueUsesSpanishFallbackInsteadOfPublishingTheRawCode()
    {
        var content = BuildContent(
            "AUD_LOGIN",
            "JSON",
            [new Dictionary<string, string> { ["accion"] = "InternalActionWithoutPresentation" }],
            ["accion"]);
        using var document = JsonDocument.Parse(content);
        var value = document.RootElement.GetProperty("rows")[0].GetProperty("accion").GetString();
        Assert.Equal("Acción no reconocida", value);
        Assert.DoesNotContain("InternalActionWithoutPresentation", content, StringComparison.Ordinal);
    }

    [Fact]
    public void ExcelKeepsLocalizedDecimalNumbersAsNativeNumericCells()
    {
        var content = BuildContent(
            "AUD_ACTIVITY",
            "EXCEL",
            [new Dictionary<string, string> { ["filas_totales"] = "12.5" }],
            ["filas_totales"]);
        using var stream = new MemoryStream(Convert.FromBase64String(content["base64:".Length..]));
        using var archive = new ZipArchive(stream);
        using var worksheet = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var sheet = XDocument.Load(worksheet);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cell = sheet.Descendants(ns + "c").Single(element => (string?)element.Attribute("r") == "A2");

        Assert.Equal("n", (string?)cell.Attribute("t"));
        Assert.Equal("12.5", cell.Element(ns + "v")!.Value);
    }

    [Fact]
    public void InvalidNumberUsesCanonicalEmptyValueInsteadOfPublishingRawContent()
    {
        var content = BuildContent(
            "AUD_ACTIVITY",
            "JSON",
            [new Dictionary<string, string> { ["filas_totales"] = "InternalNumberFailure" }],
            ["filas_totales"]);
        using var document = JsonDocument.Parse(content);

        Assert.Equal("—", document.RootElement.GetProperty("rows")[0].GetProperty("filas_totales").GetString());
        Assert.DoesNotContain("InternalNumberFailure", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AUD_LOGIN")]
    [InlineData("AUD_ACTIVITY")]
    [InlineData("APPROVAL_HISTORY")]
    [InlineData("LOAD_EVENTS")]
    [InlineData("PLATFORM_CHANGE_EVIDENCE")]
    [InlineData("CERT_CAMPAIGN_RESULTS")]
    [InlineData("CERT_DEVIATIONS")]
    [InlineData("REMEDIATION")]
    [InlineData("ORG_PERSONNEL_BY_POSITION")]
    [InlineData("ORG_STRUCTURE")]
    [InlineData("EXPECTED_MODEL")]
    [InlineData("SOD_CONFLICTS")]
    [InlineData("ACCESS_BY_PERSON")]
    [InlineData("ACCESS_BY_TECHNICAL_PLATFORM")]
    public void EveryPreferredBackendColumnHasExplicitPresentationMetadata(string reportCode)
    {
        var preferredMethod = typeof(ReportService).GetMethod("PreferredColumnsFor", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(preferredMethod);
        var columns = Assert.IsAssignableFrom<IReadOnlyList<string>>(preferredMethod.Invoke(null, [reportCode]));
        var schemaType = typeof(ReportService).Assembly.GetType("SATAxis.Infrastructure.Services.ReportColumnSchemaCatalog");
        var resolveMethod = schemaType?.GetMethod("Resolve", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(resolveMethod);
        foreach (var column in columns)
            Assert.NotNull(resolveMethod.Invoke(null, [reportCode, column]));

        var content = BuildContent(reportCode, "JSON", [], columns.ToArray());

        using var document = JsonDocument.Parse(content);
        Assert.Equal(columns.Count, document.RootElement.GetProperty("columns").GetArrayLength());
    }

    [Fact]
    public void ApprovalHistoryPrioritizesBusinessColumnsOverTheTechnicalRequestId()
    {
        var preferredMethod = typeof(ReportService).GetMethod("PreferredColumnsFor", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(preferredMethod);
        var columns = Assert.IsAssignableFrom<IReadOnlyList<string>>(preferredMethod.Invoke(null, ["APPROVAL_HISTORY"]));

        Assert.Equal("fecha_solicitud", columns[0]);
        Assert.Equal("accion", columns[1]);
        Assert.True(columns.ToList().IndexOf("solicitud") >= 16);
        Assert.Equal("ID de solicitud", ReportService.ApprovalColumnLabels["solicitud"]);
    }

    [Fact]
    public void CanonicalPresentationOfOneHundredThousandCellsStaysWithinTheDevelopmentBudget()
    {
        var rows = Enumerable.Range(0, 20_000)
            .Select(index => new Dictionary<string, string>
            {
                ["fecha"] = "2026-10-30T15:00:00Z",
                ["usuario"] = $"usuario-{index}",
                ["accion"] = "LoginSucceeded",
                ["resultado"] = "Succeeded",
                ["ip"] = "127.0.0.1"
            })
            .ToList();
        var timer = Stopwatch.StartNew();

        var content = BuildContent("AUD_LOGIN", "JSON", rows, ["fecha", "usuario", "accion", "resultado", "ip"]);

        timer.Stop();
        Assert.NotEmpty(content);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"La presentación de 100.000 celdas tardó {timer.Elapsed.TotalMilliseconds:N0} ms.");
    }

    [Fact]
    public void HtmlPreservesReadableColumnWidthsWhilePdfKeepsItsPrintLayout()
    {
        string[] columns =
        [
            "legajo", "persona", "email", "empresa", "unidad_organizativa", "tipo_unidad_organizativa",
            "sucursal", "centro_costo", "posicion_principal", "responsable_posicion_principal", "responsables_posiciones_laborales",
            "posiciones_laborales", "roles_laborales",
            "cuentas", "estado_laboral", "alta", "baja", "relaciones_completas"
        ];
        var row = columns.ToDictionary(column => column, column => $"Valor de {column}");

        var html = BuildContent("ORG_PERSONNEL_BY_POSITION", "HTML", [row], columns);
        var pdfSource = BuildContent("ORG_PERSONNEL_BY_POSITION", "PDF", [row], columns);

        Assert.Contains(".tableWrap th,.tableWrap td{min-width:140px;width:140px}", html, StringComparison.Ordinal);
        Assert.DoesNotContain(".tableWrap th,.tableWrap td{min-width:140px;width:140px}", pdfSource, StringComparison.Ordinal);
    }

    [Fact]
    public void DeviationSeverityDoesNotRenderAsATechnicalErrorDiagnostic()
    {
        var columns = new[] { "detectado", "desvio", "tipo", "severidad", "persona", "plataforma_tecnica", "estado" };
        var row = new Dictionary<string, string>
        {
            ["detectado"] = "—",
            ["desvio"] = "CERT-DEV-1",
            ["tipo"] = "Acceso indebido detectado",
            ["severidad"] = "Media",
            ["persona"] = "Martín Rojas",
            ["plataforma_tecnica"] = "Windows AD",
            ["estado"] = "Abierto"
        };

        var content = BuildContent("CERT_DEVIATIONS", "PDF", [row], columns);

        Assert.Contains("<tr><td>Sin fecha</td>", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<tr class=", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<tr class='detailRow'>", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<details class='errorDetails'>", content, StringComparison.Ordinal);
    }

    private static string BuildContent(
        string reportCode,
        string format,
        List<Dictionary<string, string>> rows,
        string[] columns)
    {
        using var db = CreateDbContext();
        var service = new ReportService(db);
        var timeZone = TimeZoneInfo.CreateCustomTimeZone("Prueba UTC-3", TimeSpan.FromHours(-3), "Prueba UTC-3", "Prueba UTC-3");
        typeof(ReportService).GetField("_reportTimeZone", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(service, timeZone);
        var method = typeof(ReportService).GetMethod("BuildReportContent", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        return Assert.IsType<string>(method.Invoke(service, new object?[]
        {
            reportCode,
            "Reporte de prueba",
            format,
            rows,
            columns,
            new Dictionary<string, string> { ["Filas"] = rows.Count.ToString() },
            null,
            null
        }));
    }

    private static SataxisDbContext CreateDbContext() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase($"canonical-report-presentation-{Guid.NewGuid():N}")
        .Options);

    private sealed class FixedTimeZoneProvider : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(
            TimeZoneInfo.CreateCustomTimeZone("Prueba UTC-3", TimeSpan.FromHours(-3), "Prueba UTC-3", "Prueba UTC-3"));

        public async Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken cancellationToken = default)
        {
            var zone = await GetAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;
            return new SystemTimeZoneDescriptor(zone.Id, zone.Id, zone.DisplayName, "-03:00", now, now.UtcDateTime);
        }
    }
}
