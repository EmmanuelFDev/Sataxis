using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationReportPresentationTests
{
    [Fact]
    public void JsonPreviewProjectsOnlyTheSelectedColumnsInTheirRequestedOrder()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new()
            {
                ["persona"] = "Ana Acosta",
                ["estado"] = "Conforme",
                ["cuenta"] = "aacosta",
                ["__internal"] = "no-visible"
            }
        };

        var content = BuildContent(rows, "JSON", columns: new[] { "estado", "persona" });
        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;

        Assert.Equal(1, root.GetProperty("total").GetInt32());
        Assert.Equal(new[] { "estado", "persona" }, root.GetProperty("columns")
            .EnumerateArray()
            .Select(column => column.GetProperty("key").GetString())
            .ToArray());
        Assert.Equal(new[] { "estado", "persona" }, root.GetProperty("rows")[0]
            .EnumerateObject()
            .Select(property => property.Name)
            .ToArray());
        Assert.False(root.GetProperty("rows")[0].TryGetProperty("cuenta", out _));
    }

    [Fact]
    public void ExcelOperationalDatesAreSingleNativeUtcColumnsAcrossOffsetsAndDaylightSaving()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["fecha"] = "2026-11-01 01:30:37 -04:00", ["alta"] = "2026-11-01" },
            new() { ["fecha"] = "2026-11-01 01:00:38 -05:00", ["alta"] = "2026-11-01" },
            new() { ["fecha"] = "2026-11-01 02:30:37 -03:00", ["alta"] = "2026-11-01" },
            new() { ["fecha"] = "—", ["alta"] = "—" }
        };
        var content = BuildContent(rows, "EXCEL", columns: new[] { "fecha", "alta" });
        using var stream = new MemoryStream(Convert.FromBase64String(content["base64:".Length..]));
        using var archive = new ZipArchive(stream);
        using var xml = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var document = System.Xml.Linq.XDocument.Load(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = document.Descendants(ns + "c").ToDictionary(x => (string)x.Attribute("r")!);
        Assert.EndsWith(" (UTC)", cells["A1"].Value);
        Assert.DoesNotContain("UTC", cells["B1"].Value);
        Assert.Equal(2, document.Descendants(ns + "row").First().Elements(ns + "c").Count());
        double Number(string reference) => double.Parse(cells[reference].Element(ns + "v")!.Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var reference in new[] { "A2", "A3", "A4" })
        {
            Assert.Equal("n", (string?)cells[reference].Attribute("t"));
            Assert.Equal("3", (string?)cells[reference].Attribute("s"));
        }
        Assert.Equal(new DateTime(2026, 11, 1, 5, 30, 37), DateTime.FromOADate(Number("A2")));
        Assert.Equal(new DateTime(2026, 11, 1, 6, 0, 38), DateTime.FromOADate(Number("A3")));
        Assert.True(Number("A2") < Number("A3"));
        Assert.Equal(Number("A2"), Number("A4"));
        Assert.Equal(new DateTime(2026, 11, 1), DateTime.FromOADate(Number("B2")));
        Assert.Null(cells["A5"].Element(ns + "v"));
    }

    [Fact]
    public void ExcelPreservesQuantitiesAndCalendarDatesAsNativeValuesButEmployeeCodesAsText()
    {
        var rows = new List<Dictionary<string, string>> { new() { ["cuentas"] = "20", ["legajo"] = "003", ["alta"] = "2026-09-13" } };
        var content = BuildContent(rows, "EXCEL", columns: new[] { "cuentas", "legajo", "alta" });
        using var stream = new MemoryStream(Convert.FromBase64String(content["base64:".Length..]));
        using var archive = new ZipArchive(stream);
        using var xml = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var document = System.Xml.Linq.XDocument.Load(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = document.Descendants(ns + "c").ToDictionary(x => (string)x.Attribute("r")!);
        Assert.Equal("n", (string?)cells["A2"].Attribute("t"));
        Assert.Equal("20", cells["A2"].Element(ns + "v")!.Value);
        Assert.Equal("inlineStr", (string?)cells["B2"].Attribute("t"));
        Assert.Equal("003", cells["B2"].Value);
        Assert.Equal("n", (string?)cells["C2"].Attribute("t"));
        Assert.Equal(new DateTime(2026, 9, 13).ToOADate(), double.Parse(cells["C2"].Element(ns + "v")!.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("2", (string?)cells["C2"].Attribute("s"));
    }

    [Fact]
    public void TextReportIncludesEverySelectedRowBeyondTheOld250RowCutoff()
    {
        var rows = Enumerable.Range(1, 300).Select(i => new Dictionary<string, string> { ["persona"] = $"Persona completa {i:000}" }).ToList();
        var content = BuildContent(rows, "TXT", columns: new[] { "persona" });
        Assert.Contains("Persona completa 001", content);
        Assert.Contains("Persona completa 300", content);
    }
    [Theory]
    [InlineData("HTML")]
    [InlineData("EXCEL")]
    public void ReportPeriodsPreserveSecondsAndDeclareTheirUtcOffset(string format)
    {
        var from = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var to = from.AddSeconds(11);
        var content = BuildContent(new List<Dictionary<string, string>>(), format, from, to);
        if (format == "EXCEL")
        {
            using var stream = new MemoryStream(Convert.FromBase64String(content["base64:".Length..]));
            using var archive = new System.IO.Compression.ZipArchive(stream);
            using var xml = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var document = System.Xml.Linq.XDocument.Load(xml);
            System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            foreach (var expected in new[] { ("Desde (UTC)", from), ("Hasta (UTC)", to) })
            {
                var row = document.Descendants(ns + "row").Single(row => row.Elements(ns + "c").First().Value == expected.Item1);
                var cell = row.Elements(ns + "c").Last();
                Assert.Equal("n", (string?)cell.Attribute("t"));
                Assert.Equal("3", (string?)cell.Attribute("s"));
                var actual = DateTime.FromOADate(double.Parse(cell.Element(ns + "v")!.Value, System.Globalization.CultureInfo.InvariantCulture));
                Assert.Equal(expected.Item2.UtcDateTime, actual);
            }
            return;
        }
        Assert.Contains("2026-09-13 06:00:37 +00:00", content);
        Assert.Contains("2026-09-13 06:00:48 +00:00", content);
    }
    [Fact]
    public void PartialEvidenceSeparatesDeviationsFromItemsWithoutEvidence()
    {
        var rows = BuildRows(compliant: 10, deviations: 503, notEvaluable: 37);

        var kpis = BuildKpis(rows);

        Assert.Equal("550", kpis["Ítems revisados"]);
        Assert.Equal("10", kpis["Sin desvíos"]);
        Assert.Equal("503", kpis["Con desvío"]);
        Assert.Equal("37", kpis["No evaluables"]);
        Assert.Equal($"{Math.Round(10m * 100m / 513m, 1)}%", kpis["% sin desvíos"]);
        Assert.Equal("6", kpis["Personas"]);
        Assert.Equal(513, rows.Count(row => row["tipo_fila"] == "Acceso evaluado"));
        Assert.Equal(37, rows.Count(row => row["tipo_fila"] == "Acceso no evaluable"));
    }

    [Fact]
    public void CertificationKpisDoNotCountCoverageRowsAsEvaluatedItems()
    {
        var rows = BuildRows(compliant: 42, deviations: 494, notEvaluable: 0);
        rows.Add(new Dictionary<string, string>
        {
            ["tipo_fila"] = "Cobertura sin accesos aplicables",
            ["persona"] = "Persona sin acceso aplicable",
            ["legajo"] = "TEST-SIN-ACCESO",
            ["resultado"] = "Sin accesos aplicables",
            ["resultado_codigo"] = CertificationAccessComparisonResults.NotApplicable,
            ["estado_remediacion"] = "Sin remediación"
        });

        var kpis = BuildKpis(rows);

        Assert.Equal("536", kpis["Ítems revisados"]);
        Assert.Equal("42", kpis["Sin desvíos"]);
        Assert.Equal("494", kpis["Con desvío"]);
        Assert.Equal("0", kpis["No evaluables"]);
        Assert.Equal($"{Math.Round(42m * 100m / 536m, 1)}%", kpis["% sin desvíos"]);
        Assert.Equal("7", kpis["Personas"]);
    }

    [Fact]
    public void OperationalContextCountsEachPersonOnceAndListsUsedConnectors()
    {
        var rows = BuildRows(compliant: 0, deviations: 62, notEvaluable: 13);

        var context = BuildOperationalContext(rows);

        Assert.Contains("Plataformas Técnicas con evidencia disponible: Windows AD", context, StringComparison.Ordinal);
        Assert.Contains("Plataformas Técnicas con evidencia incompleta: SQL Server", context, StringComparison.Ordinal);
        Assert.Contains("Fuentes de evidencia informadas: AD_NOVA; SATAXIS-TEST-CONN-COMM-SQL", context, StringComparison.Ordinal);
        Assert.Contains("Identidades alcanzadas: 6", context, StringComparison.Ordinal);
        Assert.Contains("Remediaciones vinculadas: 0", context, StringComparison.Ordinal);
        Assert.DoesNotContain("Identidades alcanzadas: 12", context, StringComparison.Ordinal);
        Assert.DoesNotContain("Aplicaciones certificadas", context, StringComparison.Ordinal);
    }

    [Fact]
    public void NoEvidenceOperationalContextDoesNotClaimSuccessfulValidation()
    {
        var rows = BuildRows(compliant: 0, deviations: 0, notEvaluable: 7);
        rows[0]["fuentes_ejecucion"] = "Windows AD Nova.com.ar || SQL Server · Gestión Comercial";

        var context = BuildOperationalContext(rows);

        Assert.Contains("ninguna fuente aportó evidencia disponible", context, StringComparison.Ordinal);
        Assert.Contains("Plataformas Técnicas con evidencia incompleta: SQL Server", context, StringComparison.Ordinal);
        Assert.Contains("Fuentes de evidencia informadas: Windows AD Nova.com.ar; SQL Server · Gestión Comercial", context, StringComparison.Ordinal);
        Assert.DoesNotContain("Windows AD Nova.com.ar · SQL Server · Gestión Comercial", context, StringComparison.Ordinal);
        Assert.DoesNotContain("se validó la información esperada", context, StringComparison.Ordinal);
        Assert.DoesNotContain("Plataformas Técnicas con evidencia disponible", context, StringComparison.Ordinal);
    }

    [Fact]
    public void CertificationReportKeepsAccountsWithoutPersonInTheTableWithoutAddingTheHierarchy()
    {
        var rows = BuildRows(compliant: 1, deviations: 0, notEvaluable: 0);
        rows[0]["tipo_fila"] = "Acceso evaluado";
        rows[0]["jerarquias_organizativas"] = "Comercial > Sucursal Centro > Cajera > Operador de Caja";
        rows.Add(new Dictionary<string, string>
        {
            ["tipo_fila"] = "Cuenta sin Identidad",
            ["persona"] = "Cuenta sin Identidad",
            ["legajo"] = "—",
            ["cuenta"] = "cuenta-huerfana",
            ["plataforma_tecnica"] = "Windows AD",
            ["aplicacion"] = "Aplicación de prueba",
            ["resultado"] = "Huérfano",
            ["resultado_codigo"] = CertificationAccessComparisonResults.Orphan
        });

        var html = BuildContent(rows, "HTML", columns: ["persona", "legajo", "plataforma_tecnica", "aplicacion", "cuenta", "resultado"]);

        Assert.DoesNotContain("Detalle jerárquico", html, StringComparison.Ordinal);
        Assert.Contains("Windows AD", html, StringComparison.Ordinal);
        Assert.Contains("Aplicación de prueba", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Comercial → Sucursal Centro → Cajera → Operador de Caja → Persona 1", html, StringComparison.Ordinal);
        Assert.Contains("Cuenta sin Identidad", html, StringComparison.Ordinal);
        Assert.Contains("cuenta-huerfana", html, StringComparison.Ordinal);
        Assert.DoesNotContain("1 OK", html, StringComparison.Ordinal);
        Assert.DoesNotContain("2 Identidades", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ExcelReportCreatesAnOpenXmlWorkbookWithSeparateCertificationSheets()
    {
        var rows = BuildRows(compliant: 1, deviations: 1, notEvaluable: 1);
        rows[0]["tipo_fila"] = "Acceso evaluado";
        rows[0]["jerarquias_organizativas"] = "Comercial > Sucursal Centro > Cajera > Operador de Caja";
        rows[0]["fuentes_ejecucion"] = "Windows AD · SQL Server";
        rows[0]["tipo_objetivo"] = "Rol Técnico";
        rows[0]["codigo_objetivo"] = "AD-PADRE";
        rows[0]["objetivo_certificable"] = "Grupo Padre";
        rows[0]["estado_evidencia"] = "Disponible";
        rows[0]["version_evaluacion"] = CertificationEvaluationVersions.Current;
        rows[0]["__certificationCapabilitiesSnapshotJson"] = JsonSerializer.Serialize(new[]
        {
            new CertificationEffectiveCapabilitySnapshot(
                70,
                "CAP-LECTURA",
                "Lectura",
                "Medium",
                [[new CertificationTechnicalRolePathStep(50, "AD-PADRE", "Grupo Padre", null)]])
        });
        rows.Add(new Dictionary<string, string>
        {
            ["tipo_fila"] = "Cuenta sin Identidad",
            ["persona"] = "Cuenta sin Identidad",
            ["legajo"] = "—",
            ["cuenta"] = "cuenta-huerfana",
            ["plataforma_tecnica"] = "Windows AD",
            ["aplicacion"] = "Aplicación de prueba",
            ["acceso"] = "Administradores",
            ["resultado"] = "Huérfano",
            ["resultado_codigo"] = CertificationAccessComparisonResults.Orphan,
            ["hallazgo"] = "Cuenta sin Identidad",
            ["severidad"] = "Alta"
        });

        var content = BuildExcel(rows);

        Assert.StartsWith("base64:", content);
        var bytes = Convert.FromBase64String(content["base64:".Length..]);
        Assert.Equal("PK", Encoding.ASCII.GetString(bytes, 0, 2));
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/worksheets/sheet6.xml"));
        Assert.Null(archive.GetEntry("xl/worksheets/sheet7.xml"));
        using var workbookReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(archive.GetEntry("xl/workbook.xml")).Open());
        var workbook = workbookReader.ReadToEnd();
        Assert.Contains("Resumen", workbook, StringComparison.Ordinal);
        Assert.Contains("Resultados", workbook, StringComparison.Ordinal);
        Assert.Contains("Capacidades efectivas", workbook, StringComparison.Ordinal);
        Assert.DoesNotContain("Rutas jerárquicas", workbook, StringComparison.Ordinal);
        Assert.Contains("Cuentas sin Identidad", workbook, StringComparison.Ordinal);
        Assert.Contains("Desvíos", workbook, StringComparison.Ordinal);
        Assert.Contains("Fuentes consultadas", workbook, StringComparison.Ordinal);
        using var capabilityReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(archive.GetEntry("xl/worksheets/sheet3.xml")).Open());
        var capabilitySheet = capabilityReader.ReadToEnd();
        Assert.Contains("CAP-LECTURA", capabilitySheet, StringComparison.Ordinal);
        Assert.Contains("Grupo Padre", capabilitySheet, StringComparison.Ordinal);
        using var orphanReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(archive.GetEntry("xl/worksheets/sheet4.xml")).Open());
        Assert.Contains("cuenta-huerfana", orphanReader.ReadToEnd(), StringComparison.Ordinal);
        using var sourcesReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(archive.GetEntry("xl/worksheets/sheet6.xml")).Open());
        Assert.Contains("SQL Server", sourcesReader.ReadToEnd(), StringComparison.Ordinal);
        foreach (var entry in archive.Entries.Where(item => item.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            Assert.DoesNotContain("Sucursal Centro", reader.ReadToEnd(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PublicReportFormatsDoNotExposeTheInternalCapabilitySnapshotColumn()
    {
        var rows = BuildRows(compliant: 1, deviations: 0, notEvaluable: 0);
        rows[0]["capacidades_efectivas"] = "Lectura [CAP-LECTURA]";
        rows[0]["__certificationCapabilitiesSnapshotJson"] = "[{\"Code\":\"CAP-LECTURA\"}]";

        var json = BuildContent(rows, "JSON", columns: new[] { "persona", "capacidades_efectivas" });

        Assert.Contains("CAP-LECTURA", json, StringComparison.Ordinal);
        Assert.DoesNotContain("__certificationCapabilitiesSnapshotJson", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CertificationRowsExposeConnectorAndCanonicalComparisonResult()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-report-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);

        var campaignId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        db.CertificationCampaigns.Add(new CertificationCampaign
        {
            Id = 1,
            PublicId = campaignId,
            Code = "CRT-TEST",
            Name = "Certificación de prueba"
        });
        db.CertificationCampaignRuns.Add(new CertificationCampaignRun
        {
            Id = 2,
            PublicId = runId,
            CertificationCampaignId = 1,
            RunNumber = "CERT-TEST",
            ScopeSnapshotJson = """
                {
                  "personContexts": [{
                    "personId": 3,
                    "personPublicId": "00000000-0000-0000-0000-000000000003",
                    "companyId": 1,
                    "personName": "Ana Acosta histórica",
                    "employeeNumber": "TEST-0001",
                    "capturedAt": "2026-08-18T10:00:00Z",
                    "formalAssignments": [{
                      "assignmentId": 31,
                      "isPrimary": true,
                      "positionId": 32,
                      "positionCode": "CAJ",
                      "positionName": "Cajera",
                      "organizationPath": [
                        { "id": 33, "code": "COM", "name": "Comercial" },
                        { "id": 34, "code": "SUC", "name": "Sucursal Centro" }
                      ]
                    }],
                    "laborRoles": [{
                      "laborRoleId": 35,
                      "code": "OPER",
                      "name": "Operador de Caja",
                      "origins": [{ "type": "Position", "sourceId": 32, "sourceName": "Cajera" }]
                    }],
                    "agileRoles": []
                  }],
                  "technicalScopeApplications": []
                }
                """,
            EvidenceSourcesJson = """
                [{"ConnectorName":"Active Directory Nova"},{"ConnectorName":"SQL Server · Gestión Comercial"}]
                """
        });
        db.Persons.Add(new Person
        {
            Id = 3,
            EmployeeNumber = "TEST-0001",
            FirstName = "Ana",
            LastName = "Acosta"
        });
        db.TechnicalPlatforms.Add(new TechnicalPlatform
        {
            Id = 4000,
            Code = "PLT-AD",
            Name = "Windows AD"
        });
        db.TechnicalConnections.Add(new TechnicalConnection
        {
            Id = 4001,
            Code = "TECH-AD-NOVA",
            Name = "Acceso Active Directory Nova",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = 4000
        });
        db.Connectors.Add(new Connector
        {
            Id = 4,
            Code = "AD_NOVA",
            Name = "Active Directory Nova",
            TechnicalConnectionId = 4001
        });
        db.TechnicalPermissions.Add(new TechnicalPermission
        {
            Id = 5,
            Code = "452_Intranet",
            Name = "452 Intranet",
            ConnectorId = 4
        });
        db.CertificationItems.Add(new CertificationItem
        {
            Id = 6,
            CertificationCampaignId = 1,
            CertificationCampaignRunId = 2,
            SequenceNumber = 1,
            PersonId = 3,
            TechnicalPermissionId = 5,
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            AccessCode = "452_Intranet",
            AccessDisplayName = "452 Intranet",
            FulfillmentTargetSnapshotJson = JsonSerializer.Serialize(new CertificationFulfillmentTargetSnapshot(
                CertificationAccessKinds.TechnicalPermission,
                5,
                "452_Intranet",
                "452 Intranet",
                new CertificationQueryOperationSnapshot("Query", 4, "AD_NOVA", "Active Directory Nova", "Automatic", "Connector", string.Empty, 60, 1, "Executor", "hash"))),
            EffectiveCapabilitiesSnapshotJson = JsonSerializer.Serialize(new[]
            {
                new CertificationEffectiveCapabilitySnapshot(5, "452_Intranet", "452 Intranet", "Medium",
                    Array.Empty<IReadOnlyList<CertificationTechnicalRolePathStep>>())
            }),
            AccessComparisonResult = CertificationAccessComparisonResults.Compliant
        });
        await db.SaveChangesAsync();

        var service = new ReportService(db);
        var rows = await BuildCertificationRowsAsync(service, runId);

        var row = Assert.Single(rows);
        Assert.Equal("Active Directory Nova", row["conector"]);
        Assert.Equal("Active Directory Nova", row["origen_acceso"]);
        Assert.Contains("Active Directory Nova", row["fuentes_ejecucion"], StringComparison.Ordinal);
        Assert.Contains("SQL Server · Gestión Comercial", row["fuentes_ejecucion"], StringComparison.Ordinal);
        Assert.Equal("Conforme", row["resultado"]);
        Assert.Equal(CertificationAccessComparisonResults.Compliant, row["resultado_codigo"]);
        Assert.Equal("Conforme", row["estado_tecnico"]);
        var unrelatedCampaignRows = await BuildCertificationRowsAsync(service, new Dictionary<string, string>
        {
            ["campaignId"] = Guid.NewGuid().ToString()
        });
        Assert.Empty(unrelatedCampaignRows);
        Assert.Equal("Permiso Técnico", row["tipo_objetivo"]);
        Assert.Equal("452_Intranet", row["codigo_objetivo"]);
        Assert.Equal("1", row["cantidad_capacidades_efectivas"]);
        Assert.Contains("452 Intranet", row["capacidades_efectivas"], StringComparison.Ordinal);
        Assert.Equal(CertificationEvaluationVersions.Current, row["version_evaluacion"]);
        Assert.Equal("Ana Acosta histórica", row["persona"]);
        Assert.Equal("Comercial > Sucursal Centro", row["unidad_organizativa"]);
        Assert.Equal("Cajera", row["posiciones_laborales"]);
        Assert.Equal("Operador de Caja", row["roles_laborales"]);
        Assert.Equal("Comercial > Sucursal Centro > Cajera > Operador de Caja", row["jerarquias_organizativas"]);

        var context = BuildOperationalContext(rows);
        Assert.Contains("Fuentes de evidencia informadas: Active Directory Nova; SQL Server · Gestión Comercial", context, StringComparison.Ordinal);
        Assert.DoesNotContain("SQL Server, Gestión Comercial", context, StringComparison.Ordinal);

        var instant = DateTimeOffset.Parse("2026-11-01T10:00:00Z");
        db.AccessRemediationTasks.AddRange(
            new AccessRemediationTask { Id = 201, TaskNumber = "REM-ANTERIOR", CertificationCampaignId = 1, CertificationItemId = 6, Status = "Pending", CreatedAt = instant },
            new AccessRemediationTask { Id = 202, TaskNumber = "REM-NUEVA", CertificationCampaignId = 1, CertificationItemId = 6, Status = "Closed", CreatedAt = instant.AddMinutes(1) },
            new AccessRemediationTask { Id = 203, TaskNumber = "REM-DESEMPATE", CertificationCampaignId = 1, CertificationItemId = 6, Status = "Verified", CreatedAt = instant.AddMinutes(1) });
        db.AccessDeviations.AddRange(
            new AccessDeviation { Id = 101, DeviationNumber = "DEV-ANTERIOR", CertificationCampaignId = 1, CertificationItemId = 6, Severity = "Low", CreatedAt = instant },
            new AccessDeviation { Id = 102, DeviationNumber = "DEV-NUEVO", CertificationCampaignId = 1, CertificationItemId = 6, Severity = "High", CreatedAt = instant.AddMinutes(1) },
            new AccessDeviation { Id = 103, DeviationNumber = "DEV-DESEMPATE", CertificationCampaignId = 1, CertificationItemId = 6, Severity = "Critical", CreatedAt = instant.AddMinutes(1) });
        await db.SaveChangesAsync();
        var latest = Assert.Single(await BuildCertificationRowsAsync(service, runId));
        Assert.Equal("Verificada", latest["estado_remediacion"]);
        Assert.Equal("Crítica", latest["severidad"]);
        Assert.Equal(3, await db.AccessRemediationTasks.CountAsync());
        Assert.Equal(3, await db.AccessDeviations.CountAsync());
    }

    [Fact]
    public async Task CertificationRowsSeparateRecipientCoverageFromSourceEvidence()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-recipient-report-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var campaignPublicId = Guid.NewGuid();
        var runPublicId = Guid.NewGuid();
        var recipientResolution = new CertificationRecipientResolutionSnapshot(
            CertificationRecipientResolutionStatuses.Missing,
            CertificationEvaluationReasonCodes.MissingRecipientAccount,
            Guid.NewGuid(),
            "APP-REC",
            "Aplicación receptora",
            Guid.NewGuid(),
            "CON-REC",
            "Conector receptor",
            0,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            Guid.NewGuid());

        db.CertificationCampaigns.Add(new CertificationCampaign
        {
            Id = 1,
            PublicId = campaignPublicId,
            Code = "CRT-REC",
            Name = "Certificación de receptor"
        });
        db.CertificationCampaignRuns.Add(new CertificationCampaignRun
        {
            Id = 2,
            PublicId = runPublicId,
            CertificationCampaignId = 1,
            RunNumber = "RUN-REC",
            StartedAt = DateTimeOffset.Parse("2026-09-13T06:00:37Z"),
            FinishedAt = DateTimeOffset.Parse("2026-09-13T01:00:39-05:00"),
            ScopeSnapshotJson = "{\"personContexts\":[],\"technicalScopeApplications\":[]}",
            EvidenceSourcesJson = "[]",
            EvaluationVersion = CertificationEvaluationVersions.Current
        });
        db.Persons.Add(new Person
        {
            Id = 3,
            EmployeeNumber = "REC-001",
            FirstName = "Diego",
            LastName = "Martínez"
        });
        db.CertificationItems.Add(new CertificationItem
        {
            Id = 4,
            CertificationCampaignId = 1,
            CertificationCampaignRunId = 2,
            SequenceNumber = 1,
            PersonId = 3,
            BusinessApplicationId = 30,
            TechnicalPlatformId = 20,
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            CanonicalAccessKey = "3|no-account|30|20|TechnicalPermission|101",
            AccessCode = "PERM-REC",
            AccessDisplayName = "Permiso con receptor pendiente",
            AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable,
            IsExpectedAccess = true,
            IsObservedAccess = false,
            AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new
            {
                evaluationReasonCode = CertificationEvaluationReasonCodes.MissingRecipientAccount,
                recipientResolution,
                evidenceAvailable = true
            }),
            EvaluationVersion = CertificationEvaluationVersions.Current
        });
        await db.SaveChangesAsync();

        var row = Assert.Single(await BuildCertificationRowsAsync(new ReportService(db), runPublicId));

        Assert.Equal("2026-09-13 06:00:37 +00:00", row["inicio_ejecucion"]);
        Assert.Equal("2026-09-13 06:00:39 +00:00", row["fin_ejecucion"]);
        Assert.Equal("Cobertura de Cuenta receptora incompleta", row["tipo_fila"]);
        Assert.Equal("Sin Cuenta receptora", row["cuenta"]);
        Assert.Equal("Aplicación receptora", row["aplicacion"]);
        Assert.Equal("Conector receptor", row["conector"]);
        Assert.Equal("Disponible", row["estado_evidencia"]);
        Assert.Equal("Cuenta receptora sin resolver", row["motivo_cobertura"]);
        Assert.Equal("Cuenta receptora sin resolver", row["hallazgo"]);
        Assert.Equal("Resolver la Cuenta receptora exacta de la Aplicación y el Conector", row["accion_recomendada"]);
        Assert.DoesNotContain("Reintentar", row["accion_recomendada"], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CertificationRoleRowsUseTheFrozenPhysicalTargetAndCapabilities()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-role-report-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);

        var campaignPublicId = Guid.NewGuid();
        var runPublicId = Guid.NewGuid();
        const long campaignId = 100;
        const long runId = 200;
        const long personId = 300;
        const long roleId = 400;
        const long permissionId = 500;
        var queryOperation = new CertificationQueryOperationSnapshot(
            "Query",
            600,
            "AD_HIST",
            "Active Directory histórico",
            "Automatic",
            "Connector",
            TechnicalRoleOperationTargetScopes.RoleOnly,
            60,
            1,
            "Executor",
            "query-hash");
        var rolePath = new[]
        {
            new CertificationTechnicalRolePathStep(roleId, "AD-PADRE", "Grupo Padre histórico", null)
        };

        db.CertificationCampaigns.Add(new CertificationCampaign
        {
            Id = campaignId,
            PublicId = campaignPublicId,
            Code = "CRT-ROLE",
            Name = "Certificación de roles"
        });
        db.CertificationCampaignRuns.Add(new CertificationCampaignRun
        {
            Id = runId,
            PublicId = runPublicId,
            CertificationCampaignId = campaignId,
            RunNumber = "CERT-ROLE",
            ScopeSnapshotJson = "{}",
            EvidenceSourcesJson = "[]"
        });
        db.Persons.Add(new Person
        {
            Id = personId,
            EmployeeNumber = "TEST-ROLE",
            FirstName = "Rosa",
            LastName = "Rol"
        });
        db.CertificationItems.Add(new CertificationItem
        {
            Id = 700,
            CertificationCampaignId = campaignId,
            CertificationCampaignRunId = runId,
            SequenceNumber = 1,
            PersonId = personId,
            TechnicalRoleId = roleId,
            AccessKind = CertificationAccessKinds.TechnicalRole,
            AccessCode = "CATALOGO-CAMBIADO",
            AccessDisplayName = "Nombre vivo cambiado",
            FulfillmentTargetSnapshotJson = JsonSerializer.Serialize(new CertificationFulfillmentTargetSnapshot(
                CertificationAccessKinds.TechnicalRole,
                roleId,
                "AD-PADRE",
                "Grupo Padre histórico",
                queryOperation)),
            EffectiveCapabilitiesSnapshotJson = JsonSerializer.Serialize(new[]
            {
                new CertificationEffectiveCapabilitySnapshot(
                    permissionId,
                    "CAP-LECTURA",
                    "Lectura histórica",
                    "Medium",
                    new[] { (IReadOnlyList<CertificationTechnicalRolePathStep>)rolePath })
            }),
            TechnicalRoleResolutionSnapshotJson = JsonSerializer.Serialize(new[]
            {
                new CertificationTechnicalRoleResolutionSnapshot(
                    roleId,
                    "AD-PADRE",
                    "Grupo Padre histórico",
                    "Query",
                    "resolution-fingerprint",
                    CertificationAccessKinds.TechnicalRole,
                    roleId,
                    new[] { (IReadOnlyList<CertificationTechnicalRolePathStep>)rolePath },
                    new[]
                    {
                        new CertificationTechnicalRoleOperationSnapshot(
                            roleId,
                            "AD-PADRE",
                            "Grupo Padre histórico",
                            TechnicalRoleMaterializationModes.PlatformEntitlement,
                            TechnicalRoleOperationTargetScopes.RoleOnly,
                            queryOperation)
                    },
                    Array.Empty<string>())
            }),
            AccessComparisonResult = CertificationAccessComparisonResults.Compliant,
            EvaluationVersion = CertificationEvaluationVersions.Current
        });
        await db.SaveChangesAsync();

        var rows = await BuildCertificationRowsAsync(new ReportService(db), runPublicId);

        var row = Assert.Single(rows);
        Assert.Equal("Rol Técnico", row["tipo_objetivo"]);
        Assert.Equal("AD-PADRE", row["codigo_objetivo"]);
        Assert.Equal("Grupo Padre histórico", row["objetivo_certificable"]);
        Assert.Equal("Active Directory histórico", row["conector"]);
        Assert.Equal("Acceso físico de plataforma", row["modo_materializacion"]);
        Assert.Equal("Sólo el Rol Técnico", row["alcance_consulta"]);
        Assert.Equal("Grupo Padre histórico", row["rol_solicitado"]);
        Assert.Equal("1", row["cantidad_capacidades_efectivas"]);
        Assert.Contains("Lectura histórica [CAP-LECTURA]", row["capacidades_efectivas"], StringComparison.Ordinal);
        Assert.DoesNotContain("Nombre vivo cambiado", row.Values);
    }

    [Fact]
    public async Task CertificationRowsKeepPeopleWithoutApplicableAccessWhenEvidenceConfirmsAbsence()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-report-empty-access-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);

        var campaignId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var connectorId = Guid.NewGuid();
        db.CertificationCampaigns.Add(new CertificationCampaign
        {
            Id = 10,
            PublicId = campaignId,
            Code = "CRT-EMPTY",
            Name = "Certificación sin accesos aplicables"
        });
        db.CertificationCampaignRuns.Add(new CertificationCampaignRun
        {
            Id = 20,
            PublicId = runId,
            CertificationCampaignId = 10,
            RunNumber = "CERT-EMPTY",
            ScopeSnapshotJson = $$"""
                {
                  "personContexts": [{
                    "personId": 30,
                    "personPublicId": "00000000-0000-0000-0000-000000000030",
                    "companyId": 1,
                    "personName": "Paula Gómez",
                    "employeeNumber": "TEST-0030",
                    "capturedAt": "2026-08-18T10:00:00Z",
                    "formalAssignments": [{
                      "assignmentId": 31,
                      "isPrimary": true,
                      "positionId": 32,
                      "positionCode": "CAJ",
                      "positionName": "Cajera",
                      "organizationPath": [{ "id": 33, "code": "COM", "name": "Comercial" }]
                    }],
                    "laborRoles": [],
                    "agileRoles": []
                  }],
                  "technicalScopeApplications": [{
                    "technicalPlatformId": 40,
                    "technicalPlatformName": "Windows AD",
                    "businessApplicationId": 50,
                    "applicationName": "Gestar",
                    "connectorIds": ["{{connectorId}}"]
                  }]
                }
                """,
            EvidenceSourcesJson = $$"""
                [{"ConnectorId":"{{connectorId}}","ConnectorName":"Active Directory Nova","Status":"Completed","Inherited":true}]
                """
        });
        await db.SaveChangesAsync();

        var rows = await BuildCertificationRowsAsync(new ReportService(db), runId);

        var row = Assert.Single(rows);
        Assert.Equal("Cobertura sin accesos aplicables", row["tipo_fila"]);
        Assert.Equal("Paula Gómez", row["persona"]);
        Assert.Equal("Windows AD", row["plataforma_tecnica"]);
        Assert.Equal("Gestar", row["aplicacion"]);
        Assert.Equal("Sin accesos aplicables", row["resultado"]);
        Assert.Equal(CertificationAccessComparisonResults.NotApplicable, row["resultado_codigo"]);
        Assert.Equal("Sin accesos aplicables", row["estado_tecnico"]);
        var kpis = BuildKpis(rows);
        Assert.Equal("0", kpis["Ítems revisados"]);
        Assert.Equal("0", kpis["Sin desvíos"]);
        Assert.Equal("0%", kpis["% sin desvíos"]);
        Assert.Equal("0", kpis["Con desvío"]);
        Assert.Equal("0", kpis["No evaluables"]);
        Assert.Equal("1", kpis["Personas"]);
    }

    [Fact]
    public async Task CertificationRowsWithNoItemsOrTechnicalApplicationsUseOnlyFrozenPopulation()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-report-empty-scope-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);

        var campaignId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var connectorId = Guid.NewGuid();
        db.CertificationCampaigns.Add(new CertificationCampaign
        {
            Id = 110,
            PublicId = campaignId,
            Code = "CRT-FROZEN-EMPTY",
            Name = "Certificación histórica sin ítems"
        });
        db.CertificationCampaignRuns.Add(new CertificationCampaignRun
        {
            Id = 120,
            PublicId = runId,
            CertificationCampaignId = 110,
            RunNumber = "CERT-FROZEN-EMPTY",
            ScopeSnapshotJson = """
                {
                  "personContexts": [{
                    "personId": 130,
                    "personPublicId": "00000000-0000-0000-0000-000000000130",
                    "companyId": 1,
                    "personName": "María Histórica",
                    "employeeNumber": "TEST-0130",
                    "capturedAt": "2026-08-18T10:00:00Z",
                    "formalAssignments": [],
                    "laborRoles": [],
                    "agileRoles": []
                  }],
                  "technicalScopeApplications": []
                }
                """,
            EvidenceSourcesJson = $$"""
                [{"ConnectorId":"{{connectorId}}","ConnectorName":"Active Directory Nova","Status":"Completed","Inherited":true}]
                """
        });
        await db.SaveChangesAsync();

        var rows = await BuildCertificationRowsAsync(new ReportService(db), runId);

        var row = Assert.Single(rows);
        Assert.Equal("Cobertura sin accesos aplicables", row["tipo_fila"]);
        Assert.Equal("María Histórica", row["persona"]);
        Assert.Equal("—", row["plataforma_tecnica"]);
        Assert.Equal("—", row["aplicacion"]);
        Assert.Equal("Sin accesos aplicables", row["resultado"]);
        Assert.Equal(CertificationAccessComparisonResults.NotApplicable, row["resultado_codigo"]);
        Assert.DoesNotContain("Sin instantánea histórica", row.Values);
        var kpis = BuildKpis(rows);
        Assert.Equal("0", kpis["Ítems revisados"]);
        Assert.Equal("1", kpis["Personas"]);
    }

    private static List<Dictionary<string, string>> BuildRows(
        int compliant,
        int deviations,
        int notEvaluable
    )
    {
        var rows = new List<Dictionary<string, string>>();
        AddRows(rows, compliant, CertificationAccessComparisonResults.Compliant, "Correcto", "AD_NOVA");
        AddRows(rows, deviations, CertificationAccessComparisonResults.Missing, "Pendiente", "AD_NOVA");
        AddRows(rows, notEvaluable, CertificationAccessComparisonResults.NotEvaluable, "No evaluable", "SATAXIS-TEST-CONN-COMM-SQL");
        return rows;
    }

    private static void AddRows(
        List<Dictionary<string, string>> rows,
        int count,
        string resultCode,
        string result,
        string connector
    )
    {
        for (var index = 0; index < count; index++)
        {
            var personNumber = rows.Count % 6 + 1;
            rows.Add(new Dictionary<string, string>
            {
                ["persona"] = $"Persona {personNumber}",
                ["legajo"] = $"TEST-{personNumber:0000}",
                ["conector"] = connector,
                ["plataforma_tecnica"] = connector == "AD_NOVA" ? "Windows AD" : "SQL Server",
                ["aplicacion"] = "Aplicación de prueba",
                ["acceso"] = $"Acceso {rows.Count + 1}",
                ["resultado"] = result,
                ["resultado_codigo"] = resultCode,
                ["tipo_fila"] = resultCode == CertificationAccessComparisonResults.NotEvaluable ? "Acceso no evaluable" : "Acceso evaluado",
                ["estado_evidencia"] = resultCode == CertificationAccessComparisonResults.NotEvaluable ? "Incompleta" : "Disponible",
                ["hallazgo"] = resultCode == CertificationAccessComparisonResults.NotEvaluable ? "No evaluable por falta de evidencia" : result,
                ["estado_remediacion"] = "Sin remediación"
            });
        }
    }

    private static IReadOnlyDictionary<string, string> BuildKpis(IReadOnlyList<Dictionary<string, string>> rows)
    {
        var method = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(method.Invoke(null, new object[] { "CERT_CAMPAIGN_RESULTS", rows }));
    }

    private static string BuildOperationalContext(IReadOnlyList<Dictionary<string, string>> rows)
    {
        var method = typeof(ReportService).GetMethod("ReportOperationalContextFor", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return Assert.IsType<string>(method.Invoke(null, new object[] { "CERT_CAMPAIGN_RESULTS", rows }));
    }

    private static string BuildExcel(List<Dictionary<string, string>> rows)
    {
        return BuildContent(rows, "EXCEL");
    }

    private static string BuildContent(
        List<Dictionary<string, string>> rows,
        string format,
        DateTimeOffset? dateFrom = null,
        DateTimeOffset? dateTo = null,
        string[]? columns = null
    )
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-report-content-{Guid.NewGuid():N}")
            .Options;
        using var db = new SataxisDbContext(options);
        var service = new ReportService(db);
        SetReportTimeZone(service);
        var method = typeof(ReportService).GetMethod("BuildReportContent", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        columns ??= new[] { "persona", "legajo", "plataforma_tecnica", "aplicacion", "acceso", "resultado" };
        return Assert.IsType<string>(method.Invoke(service, new object?[]
        {
            "CERT_CAMPAIGN_RESULTS",
            "Resultados de certificación",
            format,
            rows,
            columns,
            BuildKpis(rows),
            dateFrom,
            dateTo
        }));
    }

    private static async Task<List<Dictionary<string, string>>> BuildCertificationRowsAsync(
        ReportService service,
        Guid runId
    )
    {
        return await BuildCertificationRowsAsync(service, new Dictionary<string, string> { ["runId"] = runId.ToString() });
    }

    private static async Task<List<Dictionary<string, string>>> BuildCertificationRowsAsync(
        ReportService service,
        IReadOnlyDictionary<string, string> filters
    )
    {
        SetReportTimeZone(service);
        var method = typeof(ReportService).GetMethod("BuildCertificationRowsAsync", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        var invocation = method.Invoke(service, new object?[] { filters, null, null, 100, CancellationToken.None, null });
        var task = Assert.IsType<Task<List<Dictionary<string, string>>>>(invocation);
        return await task;
    }

    private static void SetReportTimeZone(ReportService service)
    {
        var field = typeof(ReportService).GetField("_reportTimeZone", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        field.SetValue(service, TimeZoneInfo.Utc);
    }
}
