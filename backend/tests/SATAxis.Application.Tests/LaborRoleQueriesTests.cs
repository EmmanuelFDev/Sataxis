using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class LaborRoleQueriesTests
{
    [Fact]
    public void OperationallyEffectiveAcceptsOnlyActiveNonDeletedRoles()
    {
        using var db = CreateDb();
        db.LaborRoles.AddRange(
            LaborRole(1, "Active"),
            LaborRole(2, "Inactive"),
            LaborRole(3, "Activo"),
            LaborRole(4, string.Empty),
            LaborRole(5, "Active", isDeleted: true));
        db.SaveChanges();

        var effectiveIds = db.LaborRoles
            .IgnoreQueryFilters()
            .OperationallyEffective()
            .Select(x => x.Id)
            .ToArray();

        Assert.Equal(new long[] { 1 }, effectiveIds);
    }

    [Fact]
    public void OperationallyEffectiveTranslatesDeletionAndCanonicalStatusToSql()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisLaborRoleQueryTranslation;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var sql = db.LaborRoles
            .IgnoreQueryFilters()
            .OperationallyEffective()
            .ToQueryString();

        Assert.Contains("[IsDeleted]", sql, StringComparison.Ordinal);
        Assert.Contains("[Status]", sql, StringComparison.Ordinal);
        Assert.Contains("Active", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void OperationalConsumersUseTheSharedFilterAndHistoricalReadersStaySeparate()
    {
        var consumers = new[]
        {
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Batch", "AccessImpactPopulationQuery.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationWorkbenchCatalogService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationWorkbenchLegacyScopeSelectionResolver.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "OrganizationTreeApplicationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "OrganizationUnitPositionLifecycleService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonProfileApplicationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonWorkspaceQueryService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "EffectiveAccessCalculationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "EnterpriseLookupService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "ReportService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "PositionAccessModelService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "PositionLaborRoleModelService.cs")
        };

        var root = FindRepositoryRoot();
        foreach (var consumer in consumers)
        {
            var source = File.ReadAllText(Path.Combine(root, consumer));
            Assert.Contains("OperationallyEffective(", source, StringComparison.Ordinal);
        }

        var reports = BackendSourceGroupReader.ReadInfrastructureServiceSources(root);
        Assert.Contains(
            "var laborRoles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().Where(x => laborRoleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);",
            reports,
            StringComparison.Ordinal);

        var lifecycle = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Operations", "FormalOrganizationLifecycleService.cs"));
        Assert.Contains(
            "var laborRole = await _db.LaborRoles.IgnoreQueryFilters()",
            lifecycle,
            StringComparison.Ordinal);
    }

    private static LaborRole LaborRole(
        long id,
        string status,
        bool isDeleted = false
    )
    {
        return new()
        {
            Id = id,
            Code = $"LR-{id}",
            Name = $"Rol {id}",
            Status = status,
            IsDeleted = isDeleted
        };
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SataxisDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
