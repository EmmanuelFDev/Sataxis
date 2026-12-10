using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationListReportTests
{
    [Fact]
    public async Task QueryUsesTheCanonicalApplicationListFiltersAndSpanishColumns()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"application-list-report-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        var process = new BusinessProcess
        {
            Code = "PROC-001",
            Name = "Facturación",
            Description = "Proceso de facturación",
            Status = "Active"
        };
        db.BusinessProcesses.Add(process);
        await db.SaveChangesAsync();

        var app1 = new BusinessApplication
        {
            Code = "APP-001",
            Name = "ERP Central",
            Status = "Active",
            Criticality = "High",
            Description = "Sistema central de gestión"
        };
        var app2 = new BusinessApplication
        {
            Code = "APP-002",
            Name = "Legacy App",
            Status = "Inactive",
            Criticality = "Low",
            Description = "Sistema anterior"
        };
        db.BusinessApplications.AddRange(app1, app2);
        await db.SaveChangesAsync();

        db.BusinessApplicationBusinessProcesses.Add(new BusinessApplicationBusinessProcess
        {
            BusinessApplicationId = app1.Id,
            BusinessProcessId = process.Id
        });
        await db.SaveChangesAsync();

        var management = new BusinessApplicationManagementService(db, new NullAudit());
        var service = new ReportService(
            db,
            new FixedTimeZoneProvider(),
            businessApplicationManagement: management,
            currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_APPLICATIONS"));

        var filters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["search"] = "ERP",
            ["status"] = "Active",
            ["sortBy"] = "name",
            ["sortDir"] = "asc",
            ["selectedColumns"] = "nombre,codigo,procesos_negocio,criticidad,tareas_pendientes,estado"
        });

        var report = await service.QueryAsync(new ReportQueryRequest(
            "LIST_APPLICATIONS",
            FiltersJson: filters,
            Page: 1,
            PageSize: 10));

        Assert.Equal("Listado de Aplicaciones", report.Title);
        Assert.Equal(1, report.Total);
        Assert.Equal(
            new[] { "Nombre", "Código", "Procesos de negocio", "Criticidad", "Tareas pendientes", "Estado" },
            report.Columns.Select(column => column.Label));
        var row = Assert.Single(report.Items);
        Assert.Equal("ERP Central", row["nombre"]);
        Assert.Equal("APP-001", row["codigo"]);
        Assert.Equal("Facturación", row["procesos_negocio"]);
        Assert.Equal("Alta", row["criticidad"]);
        Assert.Equal("—", row["tareas_pendientes"]);
        Assert.Equal("Activo", row["estado"]);

        var generated = await service.GenerateAsync(new GenerateReportRequest(
            "LIST_APPLICATIONS",
            "CSV",
            FiltersJson: filters));

        Assert.Equal("Completed", generated.Status);
        var run = await db.ReportRuns.IgnoreQueryFilters()
            .SingleAsync(item => item.PublicId == generated.Id);
        Assert.Contains(
            "\"Nombre\";\"Código\";\"Procesos de negocio\";\"Criticidad\";\"Tareas pendientes\";\"Estado\"",
            run.Content,
            StringComparison.Ordinal);
        Assert.Contains("\"ERP Central\"", run.Content, StringComparison.Ordinal);
        Assert.Contains("\"Alta\"", run.Content, StringComparison.Ordinal);
        Assert.Contains("\"Activo\"", run.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("Legacy App", run.Content, StringComparison.Ordinal);

        var excel = await service.GenerateAsync(new GenerateReportRequest(
            "LIST_APPLICATIONS",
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

    private sealed class NullAudit : SATAxis.Application.Abstractions.IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null) => Task.CompletedTask;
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
