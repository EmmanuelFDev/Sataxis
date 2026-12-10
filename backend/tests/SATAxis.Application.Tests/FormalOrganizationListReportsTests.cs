using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Configuration;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class FormalOrganizationListReportsTests
{
    [Fact]
    public async Task ExportsAllFormalOrganizationCatalogListsWithSpanishColumnsAndSingleSheetExcel()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"formal-org-list-reports-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        var responsible = new Person
        {
            Id = 10,
            PublicId = Guid.NewGuid(),
            FirstName = "Laura",
            LastName = "Gómez",
            EmployeeNumber = "LEG-100",
            Email = "laura.gomez@empresa.test",
            EmploymentStatus = "Active"
        };
        var unitType = new OrganizationUnitType
        {
            Id = 20,
            PublicId = Guid.NewGuid(),
            Code = "GER",
            Name = "Gerencia",
            Description = "Nivel gerencial",
            Status = "Active"
        };
        var inactiveType = new OrganizationUnitType
        {
            Id = 21,
            PublicId = Guid.NewGuid(),
            Code = "DEP-OLD",
            Name = "Departamento Histórico",
            Status = "Inactive"
        };
        var unit = new OrganizationUnit
        {
            Id = 30,
            PublicId = Guid.NewGuid(),
            Code = "UO-FIN",
            Name = "Finanzas",
            Description = "Administración financiera",
            OrganizationUnitTypeId = unitType.Id,
            ResponsiblePersonId = responsible.Id,
            Status = "Active"
        };
        var unitNoOwner = new OrganizationUnit
        {
            Id = 31,
            PublicId = Guid.NewGuid(),
            Code = "UO-AUD",
            Name = "Auditoría",
            OrganizationUnitTypeId = unitType.Id,
            ResponsiblePersonId = null,
            Status = "Inactive"
        };
        var process = new BusinessProcess
        {
            Id = 40,
            PublicId = Guid.NewGuid(),
            Code = "BP-TES",
            Name = "Tesorería",
            Description = "Gestión de pagos y cobros",
            Status = "Active"
        };
        var costCenter = new CostCenter
        {
            Id = 50,
            PublicId = Guid.NewGuid(),
            Code = "CC-001",
            Name = "Operaciones Centrales",
            Status = "Active"
        };
        var position = new Position
        {
            Id = 60,
            PublicId = Guid.NewGuid(),
            Code = "POS-ANA",
            Name = "Analista Contable",
            Description = "Conciliación contable",
            Criticality = "High",
            ResponsiblePersonId = responsible.Id,
            Status = "Active"
        };
        var laborRole = new LaborRole
        {
            Id = 70,
            PublicId = Guid.NewGuid(),
            Code = "RL-APROB",
            Name = "Aprobador de Pagos",
            Description = "Autoriza órdenes de pago",
            Criticality = "Critical",
            Status = "Active",
            CreatedAt = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 11, 15, 15, 30, 0, TimeSpan.Zero)
        };

        db.Persons.Add(responsible);
        db.OrganizationUnitTypes.AddRange(unitType, inactiveType);
        db.OrganizationUnits.AddRange(unit, unitNoOwner);
        db.BusinessProcesses.Add(process);
        db.CostCenters.Add(costCenter);
        db.Positions.Add(position);
        db.LaborRoles.Add(laborRole);
        await db.SaveChangesAsync();

        var user = new SysUser { PublicId = Guid.NewGuid(), Username = "lector-posiciones", IsActive = true };
        var reader = new SysRole { Code = "LECTOR_POSICIONES", Name = "Lector de posiciones" };
        db.AddRange(user, reader);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = reader.Id },
            new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = ReportCenterPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = PositionPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = OrganizationUnitPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = LaborRolePermissions.Read });
        await db.SaveChangesAsync();
        var service = new ReportService(db, new FixedTimeZoneProvider(),
            currentSysUser: new CertificationPdfRequester(user.Id, user.PublicId, user.Username, [reader.Code]));

        // 1. Unidades organizativas (with search + status filter + CSV + single-sheet Excel)
        var orgUnitFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["search"] = "Finanzas",
            ["status"] = "Active",
            ["sortBy"] = "name",
            ["sortDir"] = "asc",
            ["selectedColumns"] = "nombre,codigo,tipo,responsable,tareas_pendientes,estado"
        });
        var orgUnitsReport = await service.QueryAsync(new ReportQueryRequest("LIST_ORGANIZATION_UNITS", FiltersJson: orgUnitFilters, Page: 1, PageSize: 10));
        Assert.Equal("Listado de Unidades organizativas", orgUnitsReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tipo", "Responsable", "Tareas pendientes", "Estado" },
            orgUnitsReport.Columns.Select(c => c.Label));
        var orgUnitRow = Assert.Single(orgUnitsReport.Items);
        Assert.Equal("Finanzas", orgUnitRow["nombre"]);
        Assert.Equal("UO-FIN", orgUnitRow["codigo"]);
        Assert.Equal("Gerencia", orgUnitRow["tipo"]);
        Assert.Equal("Laura Gómez", orgUnitRow["responsable"]);
        Assert.Equal("Activo", orgUnitRow["estado"]);

        var csv = await service.GenerateAsync(new GenerateReportRequest("LIST_ORGANIZATION_UNITS", "CSV", FiltersJson: orgUnitFilters));
        Assert.Equal("Completed", csv.Status);
        var csvRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(item => item.PublicId == csv.Id);
        Assert.Contains("\"Nombre\";\"Código\";\"Tipo\";\"Responsable\";\"Tareas pendientes\";\"Estado\"", csvRun.Content, StringComparison.Ordinal);
        Assert.Contains("\"Finanzas\"", csvRun.Content, StringComparison.Ordinal);

        var excel = await service.GenerateAsync(new GenerateReportRequest("LIST_ORGANIZATION_UNITS", "EXCEL", FiltersJson: orgUnitFilters));
        Assert.Equal("Completed", excel.Status);
        var excelRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(item => item.PublicId == excel.Id);
        using var workbookStream = new MemoryStream(Convert.FromBase64String(excelRun.Content["base64:".Length..]));
        using var workbook = new ZipArchive(workbookStream, ZipArchiveMode.Read);
        using var workbookReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(workbook.GetEntry("xl/workbook.xml")).Open());
        var workbookXml = await workbookReader.ReadToEndAsync();
        Assert.DoesNotContain("Resumen", workbookXml, StringComparison.Ordinal);
        Assert.Contains("Resultados", workbookXml, StringComparison.Ordinal);
        Assert.NotNull(workbook.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.Null(workbook.GetEntry("xl/worksheets/sheet2.xml"));

        // Verify "Sin responsable" when ResponsiblePersonId is null
        var allUnitsReport = await service.QueryAsync(new ReportQueryRequest("LIST_ORGANIZATION_UNITS", Page: 1, PageSize: 10));
        Assert.Equal(2, allUnitsReport.Total);
        Assert.Contains(allUnitsReport.Items, row => row["codigo"] == "UO-AUD" && row["responsable"] == "Sin responsable" && row["estado"] == "Inactivo");

        // 2. Tipos de unidad
        var activeTypeFilters = JsonSerializer.Serialize(new Dictionary<string, string> { ["status"] = "Active" });
        var typesRequest = new ReportQueryRequest("LIST_ORGANIZATION_UNIT_TYPES", FiltersJson: activeTypeFilters, Page: 1, PageSize: 10);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.QueryAsync(typesRequest));
        db.AddRange(new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = OrganizationUnitTypePermissions.Read },
            new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = BusinessProcessPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = reader.Id, PermissionKey = CostCenterPermissions.Read });
        await db.SaveChangesAsync();
        var unitTypesReport = await service.QueryAsync(typesRequest);
        Assert.Equal("Listado de Tipos de unidad", unitTypesReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tareas pendientes", "Estado" },
            unitTypesReport.Columns.Select(c => c.Label));
        var typeRow = Assert.Single(unitTypesReport.Items);
        Assert.Equal("Gerencia", typeRow["nombre"]);
        Assert.Equal("GER", typeRow["codigo"]);
        Assert.Equal("Activo", typeRow["estado"]);

        // 3. Procesos de negocio
        var processReport = await service.QueryAsync(new ReportQueryRequest("LIST_BUSINESS_PROCESSES", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Procesos de negocio", processReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tareas pendientes", "Estado" },
            processReport.Columns.Select(c => c.Label));
        var processRow = Assert.Single(processReport.Items);
        Assert.Equal("Tesorería", processRow["nombre"]);
        Assert.Equal("BP-TES", processRow["codigo"]);

        // 4. Centros de costo
        var costCenterReport = await service.QueryAsync(new ReportQueryRequest("LIST_COST_CENTERS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Centros de costo", costCenterReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tareas pendientes", "Estado" },
            costCenterReport.Columns.Select(c => c.Label));
        var costCenterRow = Assert.Single(costCenterReport.Items);
        Assert.Equal("Operaciones Centrales", costCenterRow["nombre"]);
        Assert.Equal("CC-001", costCenterRow["codigo"]);

        // 5. Posiciones laborales
        var positionsReport = await service.QueryAsync(new ReportQueryRequest("LIST_POSITIONS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Posiciones laborales", positionsReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Criticidad", "Responsable", "Tareas pendientes", "Estado" },
            positionsReport.Columns.Select(c => c.Label));
        var positionRow = Assert.Single(positionsReport.Items);
        Assert.Equal("Analista Contable", positionRow["nombre"]);
        Assert.Equal("POS-ANA", positionRow["codigo"]);
        Assert.Equal("Alta", positionRow["criticidad"]);
        Assert.Equal("Laura Gómez", positionRow["responsable"]);
        Assert.Equal("Activo", positionRow["estado"]);

        // 6. Roles laborales
        var laborRolesReport = await service.QueryAsync(new ReportQueryRequest("LIST_LABOR_ROLES", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Roles laborales", laborRolesReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Criticidad", "Última modificación", "Tareas pendientes", "Estado" },
            laborRolesReport.Columns.Select(c => c.Label));
        var laborRoleRow = Assert.Single(laborRolesReport.Items);
        Assert.Equal("Aprobador de Pagos", laborRoleRow["nombre"]);
        Assert.Equal("RL-APROB", laborRoleRow["codigo"]);
        Assert.Equal("Crítica", laborRoleRow["criticidad"]);
        Assert.False(string.IsNullOrWhiteSpace(laborRoleRow["modificado"]));
        Assert.Equal("Activo", laborRoleRow["estado"]);
    }

    private sealed class FixedTimeZoneProvider : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(TimeZoneInfo.Utc);

        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult(new SystemTimeZoneDescriptor("UTC", "UTC", "UTC", "+00:00", now, now.UtcDateTime));
        }
    }
}
