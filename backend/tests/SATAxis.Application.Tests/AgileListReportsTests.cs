using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AgileListReportsTests : IDisposable
{
    private readonly string _artifactRoot = Path.Combine(Path.GetTempPath(), "sataxis-agile-reports", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, true);
    }

    [Fact]
    public async Task ExportsAllAgileCatalogListsWithSpanishColumnsAndSingleSheetExcel()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"agile-list-reports-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        var fakeAgile = new FakeAgileEnterpriseService();
        var artifacts = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = _artifactRoot }).Build());
        var service = new ReportService(
            db,
            new FixedTimeZoneProvider(),
            artifactStore: artifacts,
            agileEnterprise: fakeAgile,
            currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_AGILE_OVERVIEW", "LIST_AGILE_ROLES"));

        // 1. Tribes
        var tribeFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["search"] = "Pagos",
            ["status"] = "Activo",
            ["sortBy"] = "name",
            ["sortDir"] = "asc",
            ["selectedColumns"] = "nombre,codigo,responsable,identidades_vigentes,tareas_pendientes,estado"
        });
        var tribeReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_TRIBES", FiltersJson: tribeFilters, Page: 1, PageSize: 10));
        Assert.Equal("Listado de Tribes", tribeReport.Title);
        Assert.Equal(new[] { "Nombre", "Código", "Responsable", "Identidades vigentes", "Tareas pendientes", "Estado" },
            tribeReport.Columns.Select(c => c.Label));
        var tribeRow = Assert.Single(tribeReport.Items);
        Assert.Equal("Pagos Digitales", tribeRow["nombre"]);
        Assert.Equal("TRB-PAG", tribeRow["codigo"]);
        Assert.Equal("Ana Acosta", tribeRow["responsable"]);
        Assert.Equal("12", tribeRow["identidades_vigentes"]);
        Assert.Equal("Activo", tribeRow["estado"]);
        Assert.Equal("Pagos", fakeAgile.LastSearch);
        Assert.Equal("Activo", fakeAgile.LastStatus);

        // CSV + single-sheet Excel for Tribes
        var csv = await service.GenerateAsync(new GenerateReportRequest("LIST_AGILE_TRIBES", "CSV", FiltersJson: tribeFilters));
        Assert.Equal("Completed", csv.Status);
        var csvRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(item => item.PublicId == csv.Id);
        Assert.StartsWith("artifact:", csvRun.Content);
        await using var csvStream = await artifacts.OpenReadAsync(csvRun.Content);
        using var csvReader = new StreamReader(csvStream!);
        var csvContent = await csvReader.ReadToEndAsync();
        Assert.Contains("\"Nombre\";\"Código\";\"Responsable\";\"Identidades vigentes\";\"Tareas pendientes\";\"Estado\"", csvContent, StringComparison.Ordinal);
        Assert.Contains("\"Pagos Digitales\"", csvContent, StringComparison.Ordinal);

        var excel = await service.GenerateAsync(new GenerateReportRequest("LIST_AGILE_TRIBES", "EXCEL", FiltersJson: tribeFilters));
        Assert.Equal("Completed", excel.Status);
        var excelRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(item => item.PublicId == excel.Id);
        Assert.StartsWith("artifact:", excelRun.Content);
        await using var workbookStream = await artifacts.OpenReadAsync(excelRun.Content);
        using var workbook = new ZipArchive(workbookStream!, ZipArchiveMode.Read);
        using var workbookReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(workbook.GetEntry("xl/workbook.xml")).Open());
        var workbookXml = await workbookReader.ReadToEndAsync();
        Assert.DoesNotContain("Resumen", workbookXml, StringComparison.Ordinal);
        Assert.Contains("Resultados", workbookXml, StringComparison.Ordinal);
        Assert.NotNull(workbook.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.Null(workbook.GetEntry("xl/worksheets/sheet2.xml"));

        // 2. Squads
        var squadReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_SQUADS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Squads", squadReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Tribe", "Dueño del Producto", "Líder técnico", "Responsable funcional", "Identidades vigentes", "Tareas pendientes", "Estado" },
            squadReport.Columns.Select(c => c.Label));
        var squadRow = Assert.Single(squadReport.Items);
        Assert.Equal("Checkout", squadRow["nombre"]);
        Assert.Equal("Pagos Digitales", squadRow["tribe"]);
        Assert.Equal("Bruno Suárez", squadRow["dueno_producto"]);
        Assert.Equal("Sin responsable", squadRow["lider_tecnico"]);

        // 3. Chapters & 4. Guilds
        var chapterReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_CHAPTERS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Chapters", chapterReport.Title);
        Assert.Single(chapterReport.Items);

        var guildReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_GUILDS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Guilds", guildReport.Title);
        Assert.Single(guildReport.Items);

        // 5. Roles Agile
        var roleReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_ROLES", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Roles Agile", roleReport.Title);
        Assert.Equal(
            new[] { "Nombre", "Código", "Configuraciones", "Identidades vigentes", "Tareas pendientes", "Estado" },
            roleReport.Columns.Select(c => c.Label));
        var roleRow = Assert.Single(roleReport.Items);
        Assert.Equal("Tech Lead", roleRow["nombre"]);
        Assert.Equal("3", roleRow["configuraciones"]);
        Assert.Equal("7", roleRow["identidades_vigentes"]);

        // 6. Configuraciones de Roles Agile
        var configReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_ROLE_CONFIGURATIONS", Page: 1, PageSize: 10));
        Assert.Equal("Listado de Configuraciones de Roles Agile", configReport.Title);
        Assert.Equal(
            new[] { "Rol Agile", "Código de Rol Agile", "Tipo de estructura", "Estructura", "Acceso técnico", "Identidades vigentes", "Tareas pendientes", "Estado" },
            configReport.Columns.Select(c => c.Label));
        var configRow = Assert.Single(configReport.Items);
        Assert.Equal("Tech Lead", configRow["rol_agile"]);
        Assert.Equal("Squad", configRow["tipo_estructura"]);
        Assert.Equal("Checkout", configRow["estructura"]);
        Assert.Equal("1 rol · 2 permisos", configRow["acceso_tecnico"]);

        // 7. Vista Agile
        var overviewFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["kind"] = "Tribe",
            ["sortBy"] = "kind",
            ["sortDir"] = "asc"
        });
        var overviewReport = await service.QueryAsync(new ReportQueryRequest("LIST_AGILE_OVERVIEW", FiltersJson: overviewFilters, Page: 1, PageSize: 10));
        Assert.Equal("Listado de Vista Agile", overviewReport.Title);
        Assert.Equal(new[] { "Nombre", "Código", "Tipo", "Tareas pendientes", "Estado" },
            overviewReport.Columns.Select(c => c.Label));
        var overviewRow = Assert.Single(overviewReport.Items);
        Assert.Equal("Pagos Digitales", overviewRow["nombre"]);
        Assert.Equal("Tribe", overviewRow["tipo"]);
        Assert.Equal("Tribe", fakeAgile.LastOverviewKind);
    }

    private sealed class FakeAgileEnterpriseService : IAgileEnterpriseService
    {
        public Task<PersonAgileAssignmentTablePage> SearchPersonAgileRoleAssignmentsTableAsync(
            PersonAgileAssignmentTableRequest request, CancellationToken ct = default)
            => throw new NotSupportedException("Esta prueba de reportes no usa la tabla de Personas asignadas.");

        public Task ValidatePersonAgileRoleAssignmentAvailabilityAsync(
            SavePersonAgileRoleAssignmentRequest request, CancellationToken ct = default)
            => throw new NotSupportedException("Esta prueba de reportes no valida altas de asignaciones.");

        public string? LastSearch { get; private set; }
        public string? LastStatus { get; private set; }
        public string? LastOverviewKind { get; private set; }

        public Task<PagedResult<AgileStructureListItem>> SearchStructuresAsync(
            string kind,
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default,
            Guid? businessProcessId = null,
            string? status = null,
            string? sortBy = null,
            string? sortDir = null,
            Guid? tribeId = null,
            string? validityBucket = null)
        {
            LastSearch = search;
            LastStatus = status;

            AgileStructureListItem item = kind switch
            {
                AgileStructureKinds.Squad => new AgileStructureListItem(
                    Guid.NewGuid(), AgileStructureKinds.Squad, "SQD-CHK", "Checkout", "Pagos Digitales",
                    "Bruno Suárez", "Activo", null, null, 5, 2, 0, 2,
                    ProductOwnerName: "Bruno Suárez", TechnicalLeadName: null, FunctionalOwnerName: "Carla Díaz"),
                AgileStructureKinds.Chapter => new AgileStructureListItem(
                    Guid.NewGuid(), AgileStructureKinds.Chapter, "CHP-BE", "Backend", "",
                    "Diego Paz", "Activo", null, null, 8, 1, 0, 3),
                AgileStructureKinds.Guild => new AgileStructureListItem(
                    Guid.NewGuid(), AgileStructureKinds.Guild, "GLD-SEC", "Seguridad", "",
                    "Elena Ruiz", "Activo", null, null, 9, 1, 0, 4),
                _ => new AgileStructureListItem(
                    Guid.NewGuid(), AgileStructureKinds.Tribe, "TRB-PAG", "Pagos Digitales", "",
                    "Ana Acosta", "Activo", null, null, 12, 4, 0, 1)
            };

            return Task.FromResult(new PagedResult<AgileStructureListItem>([item], 1, page, pageSize));
        }

        public Task<AgileTransverseOverview> GetOverviewAsync(
            string? search,
            CancellationToken cancellationToken = default,
            string? status = null,
            int page = 1,
            int pageSize = 10,
            string? kind = null,
            string? sortBy = null,
            string? sortDir = null)
        {
            LastOverviewKind = kind;
            var node = new AgileTransverseNode(
                $"Tribe:{Guid.NewGuid()}", AgileStructureKinds.Tribe, Guid.NewGuid(),
                "TRB-PAG", "Pagos Digitales", "", "Ana Acosta", "Activo", 12, 4, 0);
            return Task.FromResult(new AgileTransverseOverview([node], page, pageSize, 1, 1, 12, 4, 0, 0, 0));
        }

        public Task<PagedResult<AgileRoleCatalogItem>> SearchRolesAsync(
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default,
            string? status = null,
            string? sortBy = null,
            string? sortDir = null)
        {
            var role = new AgileRoleCatalogItem(
                Guid.NewGuid(), "ARL-TL", "Tech Lead", "Referente técnico", "Activo",
                null, null, 1, 2, 3, 7, 0, 10);
            return Task.FromResult(new PagedResult<AgileRoleCatalogItem>([role], 1, page, pageSize));
        }

        public Task<PagedResult<AgileStructureRoleConfigurationItem>> SearchStructureRoleConfigurationsAsync(
            string? structureType,
            Guid? structureId,
            Guid? agileRoleId,
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default,
            string? sortBy = null,
            string? sortDir = null,
            string? status = null,
            Guid? configurationId = null)
        {
            var cfg = new AgileStructureRoleConfigurationItem(
                Guid.NewGuid(), Guid.NewGuid(), "ARL-TL", "Tech Lead", AgileStructureKinds.Squad,
                Guid.NewGuid(), "Checkout", null, null, "Activo",
                [Guid.NewGuid()], [Guid.NewGuid(), Guid.NewGuid()], 4, null, "", 20);
            return Task.FromResult(new PagedResult<AgileStructureRoleConfigurationItem>([cfg], 1, page, pageSize));
        }

        public Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchOrganizationAssignmentsAsync(OrganizationCatalogTableRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UseCaseResponse> PlanAssignmentAsync(Guid id, string operation, AgileAssignmentPlanRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UseCaseResponse> ApplyAssignmentPlanAsync(long assignmentId, long queueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AgileStructureModel?> GetStructureAsync(string kind, Guid id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AgileStructureModel> SaveStructureAsync(string kind, Guid? id, SaveAgileStructureRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task DeleteStructureAsync(string kind, Guid id, string? reason, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<long?> ResolveAgileRoleInternalIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<GovernedEntityStateDto?> GetAgileRoleOperationStateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AgileRoleModelReadModel> SaveRoleModelAsync(Guid? id, SaveAgileRoleModelRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task DeleteRoleModelAsync(Guid id, string? reason, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AgileStructureRoleConfigurationItem> AddStructureRoleConfigurationAsync(SaveAgileStructureRoleConfigurationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AgileStructureRoleConfigurationItem> UpdateStructureRoleConfigurationAsync(Guid id, SaveAgileStructureRoleConfigurationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task RemoveStructureRoleConfigurationAsync(Guid id, string? reason, CancellationToken cancellationToken = default, string? rowVersion = null) => throw new NotImplementedException();
        public Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchPersonAgileRoleAssignmentsAsync(Guid? personId, string? structureType, Guid? structureId, string? search, int page, int pageSize, CancellationToken cancellationToken = default, string? sortBy = null, string? sortDir = null, Guid? agileRoleId = null) => throw new NotImplementedException();
        public Task<(AgileValidityPeriod? EffectiveValidity, bool StructureInactive)> GetAssignmentContextValidityAsync(string structureType, Guid structureId, Guid agileRoleId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PersonAgileRoleAssignmentItem> CreatePersonAgileRoleAssignmentAsync(SavePersonAgileRoleAssignmentRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task RemovePersonAgileRoleAssignmentAsync(Guid id, string? reason, CancellationToken cancellationToken = default, string? rowVersion = null) => throw new NotImplementedException();
        public Task<long?> ResolvePersonAgileRoleAssignmentInternalIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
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
