using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersonListReportTests
{
    [Fact]
    public async Task QueryUsesTheCanonicalPersonListFiltersAndSpanishColumns()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"person-list-report-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        db.Persons.AddRange(
            new Person
            {
                EmployeeNumber = "LEG-002",
                FirstName = "Bruno",
                LastName = "Suárez",
                Email = "bruno@example.test",
                EmploymentStatus = "Inactive",
                Notes = "No debe exportarse con el filtro activo."
            },
            new Person
            {
                EmployeeNumber = "LEG-001",
                FirstName = "Ana",
                LastName = "Acosta",
                Email = "ana@example.test",
                EmploymentStatus = "Active",
                Notes = "Identidad visible en el catálogo."
            });
        await db.SaveChangesAsync();

        var reader = await GrantReadAsync(db);
        var service = new ReportService(
            db,
            new FixedTimeZoneProvider(),
            personCrud: new CrudService<Person>(db, null!),
            personBoundary: new PersonPublicBoundaryService(db),
            currentSysUser: reader);
        var filters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["search"] = "Ana",
            ["employmentStatus"] = "Active",
            ["sortBy"] = "visibleName",
            ["sortDir"] = "asc",
            ["selectedColumns"] = "nombre,notas,posicion_principal,legajo,email,tareas_pendientes,estado"
        });

        var report = await service.QueryAsync(new ReportQueryRequest(
            "LIST_PERSONS",
            FiltersJson: filters,
            Page: 1,
            PageSize: 10));

        Assert.Equal("Listado de Identidades", report.Title);
        Assert.Equal(1, report.Total);
        Assert.Equal(
            new[] { "Nombre", "Notas", "Posición laboral principal", "Legajo", "Correo electrónico", "Tareas pendientes", "Estado" },
            report.Columns.Select(column => column.Label));
        var row = Assert.Single(report.Items);
        Assert.Equal("Ana Acosta", row["nombre"]);
        Assert.Equal("Identidad visible en el catálogo.", row["notas"]);
        Assert.Equal("Sin posición principal", row["posicion_principal"]);
        Assert.Equal("LEG-001", row["legajo"]);
        Assert.Equal("ana@example.test", row["email"]);
        Assert.Equal("—", row["tareas_pendientes"]);
        Assert.Equal("Activo", row["estado"]);

        var generated = await service.GenerateAsync(new GenerateReportRequest(
            "LIST_PERSONS",
            "CSV",
            FiltersJson: filters));

        Assert.Equal("Completed", generated.Status);
        var run = await db.ReportRuns.IgnoreQueryFilters()
            .SingleAsync(item => item.PublicId == generated.Id);
        Assert.Contains(
            "\"Nombre\";\"Notas\";\"Posición laboral principal\";\"Legajo\";\"Correo electrónico\";\"Tareas pendientes\";\"Estado\"",
            run.Content,
            StringComparison.Ordinal);
        Assert.Contains("\"Ana Acosta\"", run.Content, StringComparison.Ordinal);
        Assert.Contains("\"Activo\"", run.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("Bruno Suárez", run.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("rowVersion", run.Content, StringComparison.OrdinalIgnoreCase);

        var excel = await service.GenerateAsync(new GenerateReportRequest(
            "LIST_PERSONS",
            "EXCEL",
            FiltersJson: filters));

        Assert.Equal("Completed", excel.Status);
        var excelRun = await db.ReportRuns.IgnoreQueryFilters()
            .SingleAsync(item => item.PublicId == excel.Id);
        Assert.StartsWith("base64:", excelRun.Content, StringComparison.Ordinal);
        using var workbookStream = new MemoryStream(Convert.FromBase64String(excelRun.Content["base64:".Length..]));
        using var workbook = new ZipArchive(workbookStream, ZipArchiveMode.Read);
        using var workbookReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(workbook.GetEntry("xl/workbook.xml")).Open());
        var workbookXml = await workbookReader.ReadToEndAsync();
        Assert.DoesNotContain("Resumen", workbookXml, StringComparison.Ordinal);
        Assert.Contains("Resultados", workbookXml, StringComparison.Ordinal);
        Assert.NotNull(workbook.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.Null(workbook.GetEntry("xl/worksheets/sheet2.xml"));
    }

    internal static async Task<CertificationPdfRequester> GrantReadAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "lector-identidades", Email = "lector-identidades@example.test", IsActive = true };
        var role = new SysRole { Code = "LECTOR_IDENTIDADES", Name = "Lector de identidades", IsActive = true };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id },
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = PersonPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = ReportCenterPermissions.Read });
        await db.SaveChangesAsync();
        return new CertificationPdfRequester(user.Id, user.PublicId, user.Username, [role.Code]);
    }

    private sealed class FixedTimeZoneProvider : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(TimeZoneInfo.Utc);

        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult(new SystemTimeZoneDescriptor("UTC", "UTC", "UTC", "+00:00", now, now.UtcDateTime));
        }
    }
}
