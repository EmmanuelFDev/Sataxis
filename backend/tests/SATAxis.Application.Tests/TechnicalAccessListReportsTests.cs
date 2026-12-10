using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TechnicalAccessListReportsTests
{
    [Fact]
    public async Task ExportsAllTechnicalPlatformsAndAccessCatalogListsWithSpanishColumnsAndSingleSheetExcel()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"technical-access-list-reports-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        var owner = new Person
        {
            Id = 10,
            PublicId = Guid.NewGuid(),
            FirstName = "Martín",
            LastName = "Peralta",
            EmployeeNumber = "LEG-500",
            Email = "martin.peralta@empresa.test",
            EmploymentStatus = "Active"
        };
        var platform = new TechnicalPlatform
        {
            Id = 20,
            PublicId = Guid.NewGuid(),
            Code = "PLAT-AD",
            Name = "Active Directory Corporativo",
            Type = "Directory",
            Criticality = "Critical",
            TechnicalOwnerPersonId = owner.Id,
            Status = "Active"
        };
        var app = new BusinessApplication
        {
            Id = 30,
            PublicId = Guid.NewGuid(),
            Code = "APP-CRM",
            Name = "CRM Comercial",
            Criticality = "High",
            Status = "Active"
        };
        var connection = new TechnicalConnection
        {
            Id = 40,
            PublicId = Guid.NewGuid(),
            Code = "CONN-AD",
            Name = "Conexión LDAP Principal",
            Type = "ActiveDirectoryLdap",
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        var connector = new Connector
        {
            Id = 50,
            PublicId = Guid.NewGuid(),
            Code = "CN-AD-PROD",
            Name = "Conector AD Producción",
            TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"mode\":\"Production\"}",
            Status = "Active"
        };
        var appConnector = new BusinessApplicationConnector
        {
            Id = 55,
            BusinessApplicationId = app.Id,
            ConnectorId = connector.Id
        };
        var accessResource = new TechnicalAccessResource
        {
            Id = 58,
            PublicId = Guid.NewGuid(),
            Code = "RES-CRM",
            ExternalReference = "dbo.Clientes",
            ResourcePath = "dbo.Clientes",
            TechnicalConnectionId = connection.Id
        };
        var technicalRole = new TechnicalRole
        {
            Id = 60,
            PublicId = Guid.NewGuid(),
            Code = "TR-ADMIN",
            Name = "Administrador CRM",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = app.Id,
            ConnectorId = connector.Id,
            Criticality = "High",
            Status = "Active"
        };
        var technicalPermission = new TechnicalPermission
        {
            Id = 70,
            PublicId = Guid.NewGuid(),
            Code = "TP-READ",
            Name = "Lectura Clientes",
            BusinessApplicationId = app.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = accessResource.Id,
            Criticality = "Medium",
            Status = "Active"
        };
        var account = new Account
        {
            Id = 80,
            PublicId = Guid.NewGuid(),
            Username = "mperalta",
            NormalizedUsername = "MPERALTA",
            Domain = "CORP",
            AccountType = "Named",
            TechnicalPlatformId = platform.Id,
            PersonId = owner.Id,
            IsPrivileged = true,
            Status = "Active"
        };

        db.Persons.Add(owner);
        db.TechnicalPlatforms.Add(platform);
        db.BusinessApplications.Add(app);
        db.TechnicalConnections.Add(connection);
        db.Connectors.Add(connector);
        db.BusinessApplicationConnectors.Add(appConnector);
        db.TechnicalAccessResources.Add(accessResource);
        db.TechnicalRoles.Add(technicalRole);
        db.TechnicalPermissions.Add(technicalPermission);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var service = new ReportService(db, new FixedTimeZoneProvider(),
            currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_ACCOUNTS", "LIST_TECHNICAL_CONNECTIONS", "LIST_CONNECTORS"));

        // 1. Plataformas técnicas + CSV + Excel single sheet
        var platformFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["search"] = "Directory",
            ["status"] = "Active",
            ["sortBy"] = "name",
            ["sortDir"] = "asc",
            ["selectedColumns"] = "nombre,codigo,tipo,responsable_tecnico,responsable_funcional,responsable_seguridad,criticidad,tareas_pendientes,estado"
        });
        var platformsReport = await service.QueryAsync(new ReportQueryRequest("LIST_TECHNICAL_PLATFORMS", FiltersJson: platformFilters, Page: 1, PageSize: 10));
        Assert.Equal("Listado de Plataformas técnicas", platformsReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tipo", "Responsable técnico", "Responsable funcional", "Responsable de seguridad", "Criticidad", "Tareas pendientes", "Estado" },
            platformsReport.Columns.Select(c => c.Label));
        var platformRow = Assert.Single(platformsReport.Items);
        Assert.Equal("Active Directory Corporativo", platformRow["nombre"]);
        Assert.Equal("Directorio", platformRow["tipo"]);
        Assert.Equal("Martín Peralta · LEG-500", platformRow["responsable_tecnico"]);
        Assert.Equal("Sin responsable", platformRow["responsable_funcional"]);
        Assert.Equal("Crítica", platformRow["criticidad"]);
        Assert.Equal("Activo", platformRow["estado"]);

        var csv = await service.GenerateAsync(new GenerateReportRequest("LIST_TECHNICAL_PLATFORMS", "CSV", FiltersJson: platformFilters));
        Assert.Equal("Completed", csv.Status);
        var csvRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(item => item.PublicId == csv.Id);
        Assert.Contains("\"Nombre\";\"Código\";\"Tipo\"", csvRun.Content, StringComparison.Ordinal);

        var excel = await service.GenerateAsync(new GenerateReportRequest("LIST_TECHNICAL_PLATFORMS", "EXCEL", FiltersJson: platformFilters));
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

        // 2. Roles técnicos
        var rolesReport = await service.QueryAsync(new ReportQueryRequest("LIST_TECHNICAL_ROLES", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Roles técnicos", rolesReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Plataforma Técnica", "Aplicación", "Conector", "Criticidad", "Tareas pendientes", "Estado" },
            rolesReport.Columns.Select(c => c.Label));
        var roleRow = Assert.Single(rolesReport.Items);
        Assert.Equal("Administrador CRM", roleRow["nombre"]);
        Assert.Equal("TR-ADMIN", roleRow["codigo"]);
        Assert.Equal("CRM Comercial", roleRow["aplicacion"]);
        Assert.Equal("Conector AD Producción", roleRow["conector"]);
        Assert.Equal("Alta", roleRow["criticidad"]);

        // 3. Permisos técnicos
        var permsReport = await service.QueryAsync(new ReportQueryRequest("LIST_TECHNICAL_PERMISSIONS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Permisos técnicos", permsReport.Title);
        var permRow = Assert.Single(permsReport.Items);
        Assert.Equal("Lectura Clientes", permRow["nombre"]);
        Assert.Equal("TP-READ", permRow["codigo"]);
        Assert.Equal("Media", permRow["criticidad"]);

        // 4. Cuentas (with technicalPlatformId + personId filters)
        var accountFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["technicalPlatformId"] = platform.PublicId.ToString(),
            ["personId"] = owner.PublicId.ToString(),
            ["status"] = "Active"
        });
        var accountsReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACCOUNTS", FiltersJson: accountFilters, Page: 1, PageSize: 10));
        Assert.Equal("Listado de Cuentas", accountsReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Legajo", "Plataforma Técnica", "Tipo", "Dominio", "Persona", "Clasificación", "Tareas pendientes", "Estado" },
            accountsReport.Columns.Select(c => c.Label));
        var accountRow = Assert.Single(accountsReport.Items);
        Assert.Equal("mperalta", accountRow["cuenta"]);
        Assert.Equal("LEG-500", accountRow["legajo"]);
        Assert.Equal("Active Directory Corporativo", accountRow["plataforma_tecnica"]);
        Assert.Equal("Personal", accountRow["tipo"]);
        Assert.Equal("CORP", accountRow["dominio"]);
        Assert.Equal("Martín Peralta", accountRow["persona"]);
        Assert.Equal("Privilegiada", accountRow["clasificacion"]);
        Assert.Equal("Activo", accountRow["estado"]);

        // 5. Conexiones técnicas
        var connectionsReport = await service.QueryAsync(new ReportQueryRequest("LIST_TECHNICAL_CONNECTIONS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Conexiones técnicas", connectionsReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tipo", "Plataforma Técnica", "Cant. Conectores", "Tareas pendientes", "Estado" },
            connectionsReport.Columns.Select(c => c.Label));
        var connRow = Assert.Single(connectionsReport.Items);
        Assert.Equal("Conexión LDAP Principal", connRow["nombre"]);
        Assert.Equal("Active Directory / LDAP", connRow["tipo"]);
        Assert.Equal("1", connRow["cantidad_conectores"]);

        // 6. Conectores
        var connectorsReport = await service.QueryAsync(new ReportQueryRequest("LIST_CONNECTORS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Conectores", connectorsReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tipo", "Plataforma Técnica", "Conexión", "Ambiente", "Tareas pendientes", "Estado" },
            connectorsReport.Columns.Select(c => c.Label));
        var connectorRow = Assert.Single(connectorsReport.Items);
        Assert.Equal("Conector AD Producción", connectorRow["nombre"]);
        Assert.Equal("Conexión LDAP Principal", connectorRow["conexion"]);
        Assert.Equal("Producción", connectorRow["ambiente"]);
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
