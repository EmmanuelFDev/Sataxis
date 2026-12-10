using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AuditActivityReportTests
{
    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"audit-activity-report-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.SystemParameters.Add(new SystemParameter
        {
            Key = SystemTimeZoneParameter.Key,
            Value = "America/Argentina/Buenos_Aires"
        });
        db.SaveChanges();
        return db;
    }

    [Fact]
    public async Task ThreeFieldModificationProducesSingleRowWithDeterministicOrderAndDefaultColumns()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            Justification = "Actualización integral",
            OldValuesJson = """{"name":"Responsable","detail":"Texto anterior","status":"Active"}""",
            NewValuesJson = """{"name":"Responsable principal","detail":"Texto nuevo","status":"Inactive"}"""
        });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new("AUD_ACTIVITY"));

        Assert.Equal(
            new[]
            {
                "fecha", "accion", "usuario", "solicitado_por", "entidad", "registro",
                "motivo", "resultado"
            },
            page.Columns.Select(c => c.Key).ToArray());

        var row = Assert.Single(page.Items);
        Assert.Equal("Responsable principal", row["registro"]);
        Assert.False(row.ContainsKey("antes"));
        Assert.False(row.ContainsKey("despues"));
        Assert.False(row.ContainsKey("campos_modificados"));
        Assert.False(row.ContainsKey("cambio"));
        Assert.Equal("Cambio de datos", row["categoria"]);
        Assert.True(row.ContainsKey("codigo"));
        Assert.DoesNotContain(page.Columns, column => column.Key == "categoria");
        Assert.DoesNotContain(page.Columns, column => column.Key == "codigo");

        var actionOnly = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"accion"}"""));
        Assert.Equal(new[] { "accion" }, actionOnly.Columns.Select(column => column.Key).ToArray());
        Assert.Equal("Cambio de datos", actionOnly.Items[0]["categoria"]);
        Assert.True(actionOnly.Items[0].ContainsKey("codigo"));

        var withSummary = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"campos_modificados,cambio"}"""));
        Assert.Equal("Resumen del cambio", withSummary.Columns.Single(c => c.Key == "cambio").Label);
        Assert.Equal("Detalle\nEstado\nNombre", withSummary.Items[0]["campos_modificados"]);
        Assert.Contains("Detalle: Texto anterior → Texto nuevo", withSummary.Items[0]["cambio"]);
    }

    [Fact]
    public async Task WorkerExecutionKeepsHumanRequesterAndReasonAuthorVisible()
    {
        await using var db = CreateDbContext();
        var requesterId = Guid.NewGuid();
        var originTaskId = Guid.NewGuid();
        var person = new Person
        {
            EmployeeNumber = "AUD-REQUESTER",
            FirstName = "Ana",
            LastName = "Pérez",
            Email = "ana.perez@ejemplo.test"
        };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        db.SysUsers.Add(new SysUser
        {
            PublicId = requesterId,
            Username = "aperez",
            DisplayName = "Etiqueta no canónica",
            Email = person.Email,
            PersonId = person.Id
        });
        db.AuditLogs.Add(new AuditLog
        {
            Username = "SATAxis.Worker",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            OldValuesJson = """{"name":"Anterior"}""",
            NewValuesJson = """{"name":"Nuevo"}""",
            OperationReasonContextJson = OperationReasonContextStorage.Write(new(
                "HumanCaptured", "Human", requesterId, "Human", requesterId, originTaskId, true))
        });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"usuario,solicitado_por,autor_motivo,tarea_origen"}"""));

        var row = Assert.Single(page.Items);
        Assert.Equal("SATAxis.Worker", row["usuario"]);
        Assert.Equal("aperez\nAna Pérez", row["solicitado_por"]);
        Assert.Equal("aperez\nAna Pérez", row["autor_motivo"]);
        Assert.Equal(originTaskId.ToString(), row["tarea_origen"]);
        Assert.Equal("Ejecutado por", page.Columns.Single(x => x.Key == "usuario").Label);
        Assert.Equal("Solicitado por", page.Columns.Single(x => x.Key == "solicitado_por").Label);
    }

    [Theory]
    [InlineData("definition")]
    [InlineData("profile")]
    [InlineData("attributes")]
    [InlineData("proposal")]
    public async Task LegacyGovernedEnvelopesCompareOnlyTheirBusinessSnapshot(string wrapper)
    {
        await using var db = CreateDbContext();
        var after = new Dictionary<string, object?>
        {
            [wrapper] = new { name = "Nombre nuevo", description = "Conservar", status = "Active" },
            ["taskId"] = Guid.NewGuid(),
            ["intent"] = new { changedProperties = new[] { "name" } }
        };
        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            OldValuesJson = """{"name":"Nombre anterior","description":"Conservar","status":"Active"}""",
            NewValuesJson = JsonSerializer.Serialize(after)
        });
        await db.SaveChangesAsync();

        var row = Assert.Single((await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY", FiltersJson: """{"selectedColumns":"campos_modificados,antes,despues"}"""))).Items);
        Assert.Equal("Nombre", row["campos_modificados"]);
        Assert.Equal("Nombre: Nombre anterior", row["antes"]);
        Assert.Equal("Nombre: Nombre nuevo", row["despues"]);
    }

    [Fact]
    public async Task CanonicalEvidenceIgnoresContextAndComparesOnlyEffectiveBusinessChanges()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            OldValuesJson = """{"snapshot":{"name":"Nombre anterior","description":"Conservar","status":"Active"}}""",
            NewValuesJson = """{"snapshot":{"name":"Nombre nuevo","description":"Conservar","status":"Active"},"context":{"taskId":"11111111-1111-1111-1111-111111111111","intent":{"changedProperties":["name"]}}}"""
        });
        await db.SaveChangesAsync();

        var row = Assert.Single((await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY", FiltersJson: """{"selectedColumns":"campos_modificados,antes,despues"}"""))).Items);
        Assert.Equal("Nombre", row["campos_modificados"]);
        Assert.Equal("Nombre: Nombre anterior", row["antes"]);
        Assert.Equal("Nombre: Nombre nuevo", row["despues"]);
        Assert.DoesNotContain("Tarea", row["campos_modificados"]);
        Assert.DoesNotContain("Intent", row["campos_modificados"]);
    }

    [Fact]
    public async Task CanonicalCreationAndDeletionUseEmptyOppositeSides()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.AddRange(
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2), Username = "auditor", Action = "Create",
                Category = "CambioDatos", TargetEntityType = nameof(Position), TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success", NewValuesJson = """{"snapshot":{"name":"Nueva posición","status":"Active"},"context":{"intent":null}}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1), Username = "auditor", Action = "Delete",
                Category = "CambioDatos", TargetEntityType = nameof(Position), TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success", OldValuesJson = """{"snapshot":{"name":"Posición eliminada","status":"Active"}}"""
            });
        await db.SaveChangesAsync();

        var rows = (await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY", FiltersJson: """{"selectedColumns":"campos_modificados,antes,despues"}"""))).Items;
        Assert.Equal(2, rows.Count);
        Assert.Equal("Estado: Activo\nNombre: Posición eliminada", rows[0]["antes"]);
        Assert.Equal("Estado: Sin valor\nNombre: Sin valor", rows[0]["despues"]);
        Assert.Equal("Estado: Sin valor\nNombre: Sin valor", rows[1]["antes"]);
        Assert.Equal("Estado: Activo\nNombre: Nueva posición", rows[1]["despues"]);
    }

    [Fact]
    public async Task CreationAndDeletionFormatEmptySidesWithSinValor()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.AddRange(
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2),
                Username = "auditor",
                Action = "Create",
                Category = "CambioDatos",
                TargetEntityType = nameof(Position),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = "{}",
                NewValuesJson = """{"name":"Analista","status":"Active","description":""}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                Username = "auditor",
                Action = "SoftDelete",
                Category = "CambioDatos",
                TargetEntityType = nameof(Position),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = """{"name":"Analista saliente","status":"Active","isDeleted":false}""",
                NewValuesJson = """{"isDeleted":true}"""
            });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"accion,campos_modificados,antes,despues"}"""));
        Assert.Equal(2, page.Items.Count);

        var deletion = page.Items[0];
        Assert.Equal("Baja de registro", deletion["accion"]);
        Assert.Equal("Estado\nNombre", deletion["campos_modificados"]);
        Assert.Equal("Estado: Activo\nNombre: Analista saliente", deletion["antes"]);
        Assert.Equal("Estado: Sin valor\nNombre: Sin valor", deletion["despues"]);

        var creation = page.Items[1];
        Assert.Equal("Alta de registro", creation["accion"]);
        Assert.Equal("Estado\nNombre", creation["campos_modificados"]);
        Assert.Equal("Estado: Sin valor\nNombre: Sin valor", creation["antes"]);
        Assert.Equal("Estado: Activo\nNombre: Analista", creation["despues"]);
    }

    [Fact]
    public async Task EmptyToValueAndValueToEmptyUseSinValorAndNoDataChangeUsesDash()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.AddRange(
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-3),
                Username = "auditor",
                Action = "Update",
                Category = "CambioDatos",
                TargetEntityType = nameof(Position),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = """{"name":"Puesto","detail":"","notes":"Nota previa"}""",
                NewValuesJson = """{"name":"Puesto","detail":"Nuevo detalle","notes":""}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2),
                Username = "auditor",
                Action = "ReportGenerated",
                Category = "Reporte",
                TargetEntityType = nameof(ReportRun),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = "{}",
                NewValuesJson = "{}"
            });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"campos_modificados,antes,despues"}"""));
        var noDataChange = page.Items[0];
        Assert.Equal("—", noDataChange["campos_modificados"]);
        Assert.Equal("—", noDataChange["antes"]);
        Assert.Equal("—", noDataChange["despues"]);

        var update = page.Items[1];
        Assert.Equal("Detalle\nNotas", update["campos_modificados"]);
        Assert.Equal("Detalle: Sin valor\nNotas: Nota previa", update["antes"]);
        Assert.Equal("Detalle: Nuevo detalle\nNotas: Sin valor", update["despues"]);
    }

    [Fact]
    public async Task FormatsReferencesCollectionsEnumsDatesAndOmitsSecretsAndTechnicalMetadata()
    {
        await using var db = CreateDbContext();
        var oldRespId = Guid.NewGuid();
        var newRespId = Guid.NewGuid();
        var role1Id = Guid.NewGuid();
        var role2Id = Guid.NewGuid();
        var refNames = JsonSerializer.Serialize(new[]
        {
            new { EntityType = nameof(Person), InternalId = 10L, PublicId = oldRespId, Name = "Ana Pérez", Secondary = "E001" },
            new { EntityType = nameof(Person), InternalId = 11L, PublicId = newRespId, Name = "Luis Gómez", Secondary = "E002" },
            new { EntityType = nameof(TechnicalRole), InternalId = 20L, PublicId = role1Id, Name = "Rol Lectura", Secondary = "ROL_R" },
            new { EntityType = nameof(TechnicalRole), InternalId = 21L, PublicId = role2Id, Name = "Rol Escritura", Secondary = "ROL_W" },
        });

        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            ChangeReferenceNamesJson = refNames,
            OldValuesJson = JsonSerializer.Serialize(new
            {
                id = 999,
                rowVersion = "OLD_RV",
                password = "OLD_SECRET_PASSWORD",
                apiKey = "OLD_API_KEY",
                token = "Bearer OLD_TOKEN",
                responsiblePersonId = oldRespId,
                technicalRoleIds = new[] { role1Id },
                criticality = "Low",
                validFrom = "2026-03-10T15:00:00Z",
                notes = "Línea 1\nLínea 2"
            }),
            NewValuesJson = JsonSerializer.Serialize(new
            {
                id = 1000,
                rowVersion = "NEW_RV",
                password = "NEW_SECRET_PASSWORD",
                apiKey = "NEW_API_KEY",
                token = "Bearer NEW_TOKEN",
                responsiblePersonId = newRespId,
                technicalRoleIds = new[] { role1Id, role2Id },
                criticality = "High",
                validFrom = "2026-04-15T18:30:00Z",
                notes = "Línea A\nLínea B"
            })
        });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"campos_modificados,antes,despues"}"""));
        var row = Assert.Single(page.Items);

        Assert.Equal("Criticidad\nNotas\nResponsable\nRoles Técnicos\nVigencia desde", row["campos_modificados"]);
        Assert.Equal(
            "Criticidad: Baja\nNotas: Línea 1, Línea 2\nResponsable: Ana Pérez (E001)\nRoles Técnicos: Rol Lectura (ROL_R)\nVigencia desde: 2026-03-10 12:00:00 -03:00",
            row["antes"]);
        Assert.Equal(
            "Criticidad: Alta\nNotas: Línea A, Línea B\nResponsable: Luis Gómez (E002)\nRoles Técnicos: Rol Escritura (ROL_W), Rol Lectura (ROL_R)\nVigencia desde: 2026-04-15 15:30:00 -03:00",
            row["despues"]);

        var combined = $"{row["campos_modificados"]}\n{row["antes"]}\n{row["despues"]}";
        foreach (var forbidden in new[] { "SECRET", "API_KEY", "TOKEN", "OLD_RV", "NEW_RV", "999", "1000", " · " })
            Assert.DoesNotContain(forbidden, combined);
    }

    [Fact]
    public async Task MultipleEntitiesAndGovernedRequestVsApplicationRemainSeparateRows()
    {
        await using var db = CreateDbContext();
        var correlation = "corr-multi-1";
        var personId = Guid.NewGuid();
        var unitId = Guid.NewGuid();

        db.AuditLogs.AddRange(
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-3),
                CorrelationId = correlation,
                Username = "solicitante",
                Action = "RequestPersonChange",
                Category = "Actividad",
                TargetEntityType = nameof(Person),
                TargetEntityPublicId = personId,
                Result = "Success",
                OldValuesJson = """{"firstName":"Ana","lastName":"Pérez"}""",
                NewValuesJson = """{"firstName":"Ana María","lastName":"Pérez"}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2),
                CorrelationId = correlation,
                Username = "worker",
                Action = "Update",
                Category = "CambioDatos",
                TargetEntityType = nameof(Person),
                TargetEntityPublicId = personId,
                Result = "Success",
                OldValuesJson = """{"firstName":"Ana","lastName":"Pérez"}""",
                NewValuesJson = """{"firstName":"Ana María","lastName":"Pérez"}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                CorrelationId = correlation,
                Username = "auditor",
                Action = "Update",
                Category = "CambioDatos",
                TargetEntityType = nameof(OrganizationUnit),
                TargetEntityPublicId = unitId,
                Result = "Success",
                OldValuesJson = """{"name":"Finanzas"}""",
                NewValuesJson = """{"name":"Finanzas Corporativas"}"""
            });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: """{"selectedColumns":"accion,entidad,registro,despues"}"""));
        Assert.Equal(3, page.Items.Count);
        Assert.Contains(page.Items, r => r["accion"] == "Cambio de identidad solicitado" && r["despues"] == "Nombres: Ana María");
        Assert.Contains(page.Items, r => r["accion"] == "Modificación de registro" && r["entidad"] == "Identidad" && r["despues"] == "Nombres: Ana María");
        Assert.Contains(page.Items, r => r["entidad"] == "Unidad organizativa" && r["registro"] == "Finanzas Corporativas");
    }

    [Fact]
    public async Task RecordIdentificationFollowsHistoricalResolutionHierarchyWithoutQueryingLiveCatalog()
    {
        await using var db = CreateDbContext();
        var liveUnitId = Guid.NewGuid();
        db.OrganizationUnits.Add(new OrganizationUnit
        {
            PublicId = liveUnitId,
            Code = "ACTUAL",
            Name = "Nombre Renombrado Hoy"
        });
        await db.SaveChangesAsync();

        var fallbackGuid = Guid.NewGuid();
        var personId = Guid.NewGuid();
        var unitPosId = Guid.NewGuid();
        var relationNames = JsonSerializer.Serialize(new[]
        {
            new { EntityType = nameof(Person), InternalId = 1L, PublicId = personId, Name = "Ana Histórica", Secondary = "E10" },
            new { EntityType = nameof(OrganizationUnitPosition), InternalId = 2L, PublicId = unitPosId, Name = "Finanzas / Analista", Secondary = "" },
        });

        db.AuditLogs.AddRange(
            // 1. Nombre capturado (debe prevalecer sobre el catálogo actual "Nombre Renombrado Hoy")
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-4),
                Username = "auditor",
                Action = "Update",
                Category = "CambioDatos",
                TargetEntityType = nameof(OrganizationUnit),
                TargetEntityPublicId = liveUnitId,
                Result = "Success",
                OldValuesJson = """{"name":"Nombre Histórico"}""",
                NewValuesJson = """{"name":"Nombre Histórico"}"""
            },
            // 2. Identificador público capturado (sin nombre/código en JSON)
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-3),
                Username = "auditor",
                Action = "Update",
                Category = "CambioDatos",
                TargetEntityType = nameof(OrganizationUnit),
                TargetEntityPublicId = fallbackGuid,
                Result = "Success",
                OldValuesJson = """{"status":"Active"}""",
                NewValuesJson = """{"status":"Inactive"}"""
            },
            // 3. Relaciones históricas capturadas para entidad intermedia sin PublicId ni nombre directo
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2),
                Username = "auditor",
                Action = "Create",
                Category = "CambioDatos",
                TargetEntityType = nameof(PersonOrganizationalAssignment),
                TargetEntityPublicId = null,
                Result = "Success",
                ChangeReferenceNamesJson = relationNames,
                OldValuesJson = "{}",
                NewValuesJson = JsonSerializer.Serialize(new { personId, organizationUnitPositionId = unitPosId })
            },
            // 4. Último recurso
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                Username = "auditor",
                Action = "Update",
                Category = "CambioDatos",
                TargetEntityType = "ActionGovernanceSettings",
                TargetEntityPublicId = null,
                Result = "Success",
                OldValuesJson = """{"allowRequesterSelfApproval":false}""",
                NewValuesJson = """{"allowRequesterSelfApproval":true}"""
            });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new("AUD_ACTIVITY"));
        Assert.Equal(AuditRecordIdentifierResolver.FallbackLabel, page.Items[0]["registro"]);
        Assert.Equal("Ana Histórica (E10) / Finanzas / Analista", page.Items[1]["registro"]);
        Assert.Equal(fallbackGuid.ToString(), page.Items[2]["registro"]);
        Assert.Equal("Nombre Histórico", page.Items[3]["registro"]);
    }

    [Theory]
    [InlineData("Baja de registro")]
    [InlineData("SoftDelete")]
    [InlineData("Delete")]
    public async Task ActionFilterBajaDeRegistroMatchesBothDeleteAndSoftDeleteOnly(string filterValue)
    {
        await using var db = CreateDbContext();
        db.AuditLogs.AddRange(
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-3),
                Username = "auditor",
                Action = "Delete",
                Category = "CambioDatos",
                TargetEntityType = nameof(Position),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = """{"name":"Registro Delete"}""",
                NewValuesJson = "{}"
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2),
                Username = "auditor",
                Action = "SoftDelete",
                Category = "CambioDatos",
                TargetEntityType = nameof(Position),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = """{"name":"Registro SoftDelete"}""",
                NewValuesJson = """{"isDeleted":true}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                Username = "auditor",
                Action = "DeleteConnector",
                Category = "CambioDatos",
                TargetEntityType = nameof(Connector),
                TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success",
                OldValuesJson = """{"name":"Conector X"}""",
                NewValuesJson = "{}"
            });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: JsonSerializer.Serialize(new Dictionary<string, string> { ["column_accion"] = filterValue })));

        Assert.Equal(2, page.Items.Count);
        Assert.All(page.Items, row => Assert.Equal("Baja de registro", row["accion"]));
        Assert.DoesNotContain(page.Items, row => row["registro"] == "Conector X");
    }

    [Fact]
    public async Task ActionFilterAcceptsMultipleValuesWithOrSemantics()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.AddRange(
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-3), Username = "auditor", Action = "Create",
                Category = "CambioDatos", TargetEntityType = nameof(Position), TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success", NewValuesJson = """{"name":"Registro creado"}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2), Username = "auditor", Action = "Update",
                Category = "CambioDatos", TargetEntityType = nameof(Position), TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success", OldValuesJson = """{"name":"Anterior"}""", NewValuesJson = """{"name":"Actualizado"}"""
            },
            new AuditLog
            {
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1), Username = "auditor", Action = "Delete",
                Category = "CambioDatos", TargetEntityType = nameof(Position), TargetEntityPublicId = Guid.NewGuid(),
                Result = "Success", OldValuesJson = """{"name":"Registro eliminado"}"""
            });
        await db.SaveChangesAsync();

        var selectedActions = JsonSerializer.Serialize(new[] { "Create", "Delete" });
        var page = await new ReportService(db).QueryAsync(new(
            "AUD_ACTIVITY",
            FiltersJson: JsonSerializer.Serialize(new Dictionary<string, string> { ["accion"] = selectedActions })));

        Assert.Equal(2, page.Items.Count);
        Assert.Contains(page.Items, row => row["accion"] == "Alta de registro");
        Assert.Contains(page.Items, row => row["accion"] == "Baja de registro");
        Assert.DoesNotContain(page.Items, row => row["accion"] == "Modificación de registro");
    }

    [Fact]
    public async Task InteractiveAuditQueryIncludesTypedDetailMetadataWithoutExposingItAsAColumn()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            OldValuesJson = """{"name":"Anterior"}""",
            NewValuesJson = """{"name":"Nuevo"}"""
        });
        await db.SaveChangesAsync();

        var page = await new ReportService(db).QueryAsync(new("AUD_ACTIVITY"));
        var row = Assert.Single(page.Items);
        Assert.DoesNotContain(page.Columns, column => column.Key == "__audit_detail");
        Assert.DoesNotContain(page.AvailableColumns, column => column.Key == "__audit_detail");

        using var detail = JsonDocument.Parse(row["__audit_detail"]);
        Assert.Equal("Update", detail.RootElement.GetProperty("row").GetProperty("action").GetString());
        var presentation = detail.RootElement.GetProperty("changePresentation");
        Assert.Equal("Comparison", presentation.GetProperty("changePresentation").GetString());
        Assert.Single(presentation.GetProperty("changes").EnumerateArray());
    }

    [Fact]
    public async Task AllExportFormatsPreserveAllFiveChangesWithExpectedFormatting()
    {
        await using var db = CreateDbContext();
        db.AuditLogs.Add(new AuditLog
        {
            Username = "auditor",
            Action = "Update",
            Category = "CambioDatos",
            TargetEntityType = nameof(Position),
            TargetEntityPublicId = Guid.NewGuid(),
            Result = "Success",
            OldValuesJson = """{"code":"P1","name":"Nombre <old>","description":"Desc vieja","detail":"Det viejo","status":"Active"}""",
            NewValuesJson = """{"code":"P2","name":"Nombre <new>","description":"Desc nueva","detail":"Det nuevo","status":"Inactive"}"""
        });
        await db.SaveChangesAsync();

        var service = new ReportService(db);
        const string selected = """{"selectedColumns":"registro,campos_modificados,antes,despues"}""";
        var expectedFields = new[] { "Código", "Descripción", "Detalle", "Estado", "Nombre" };

        // 1. JSON
        await service.GenerateAsync(new("AUD_ACTIVITY", "JSON", FiltersJson: selected));
        var jsonRun = await db.ReportRuns.OrderByDescending(x => x.Id).FirstAsync();
        using (var doc = JsonDocument.Parse(jsonRun.Content))
        {
            var row = doc.RootElement.GetProperty("rows")[0];
            Assert.Equal(string.Join("\n", expectedFields), row.GetProperty("campos_modificados").GetString());
            Assert.Contains("Nombre: Nombre <old>", row.GetProperty("antes").GetString());
            Assert.Contains("Nombre: Nombre <new>", row.GetProperty("despues").GetString());
        }

        // 2. CSV
        await service.GenerateAsync(new("AUD_ACTIVITY", "CSV", FiltersJson: selected));
        var csvRun = await db.ReportRuns.OrderByDescending(x => x.Id).FirstAsync();
        using (var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(new StringReader(csvRun.Content)))
        {
            parser.SetDelimiters(";");
            parser.HasFieldsEnclosedInQuotes = true;
            var headers = parser.ReadFields()!;
            var values = parser.ReadFields()!;
            Assert.Equal(string.Join("\n", expectedFields), values[Array.IndexOf(headers, "Campos modificados")]);
            Assert.Contains("Estado: Activo", values[Array.IndexOf(headers, "Antes")]);
            Assert.Contains("Estado: Inactivo", values[Array.IndexOf(headers, "Después")]);
        }

        // 3. HTML y PDF
        foreach (var fmt in new[] { "HTML", "PDF" })
        {
            await service.GenerateAsync(new("AUD_ACTIVITY", fmt, FiltersJson: selected));
            var htmlRun = await db.ReportRuns.OrderByDescending(x => x.Id).FirstAsync();
            Assert.Contains("Código<br>Descripción<br>Detalle<br>Estado<br>Nombre", htmlRun.Content);
            Assert.Contains("Nombre: Nombre &lt;old&gt;", htmlRun.Content);
            Assert.Contains("Nombre: Nombre &lt;new&gt;", htmlRun.Content);
        }

        // 4. TXT
        await service.GenerateAsync(new("AUD_ACTIVITY", "TXT", FiltersJson: selected));
        var txtRun = await db.ReportRuns.OrderByDescending(x => x.Id).FirstAsync();
        var dataLines = txtRun.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith("Registro:", StringComparison.Ordinal))
            .ToArray();
        var txtLine = Assert.Single(dataLines);
        Assert.Contains("Campos modificados: Código | Descripción | Detalle | Estado | Nombre", txtLine);
        Assert.Contains("Antes: Código: P1 | Descripción: Desc vieja | Detalle: Det viejo | Estado: Activo | Nombre: Nombre <old>", txtLine);
        Assert.DoesNotContain(" · ", txtLine);

        // 5. Excel
        await service.GenerateAsync(new("AUD_ACTIVITY", "EXCEL", FiltersJson: selected));
        var excelRun = await db.ReportRuns.OrderByDescending(x => x.Id).FirstAsync();
        var bytes = Convert.FromBase64String(excelRun.Content[ReportWorkbookBuilder.Base64Prefix.Length..]);
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var stylesXml = new StreamReader(archive.GetEntry("xl/styles.xml")!.Open(), Encoding.UTF8).ReadToEnd();
        Assert.Contains("""vertical="top" wrapText="1""", stylesXml);
        var sheetXml = XDocument.Parse(new StreamReader(archive.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8).ReadToEnd());
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = sheetXml.Descendants(ns + "c").ToDictionary(c => c.Attribute("r")!.Value, c => c);
        Assert.Equal("4", cells["B2"].Attribute("s")?.Value);
        Assert.Equal("4", cells["C2"].Attribute("s")?.Value);
        Assert.Equal("4", cells["D2"].Attribute("s")?.Value);
        Assert.Equal(string.Join("\n", expectedFields), cells["B2"].Value);
        Assert.Contains("Estado: Activo", cells["C2"].Value);
        Assert.Contains("Estado: Inactivo", cells["D2"].Value);
    }
}
