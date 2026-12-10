using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PersonOrganizationalAssignmentQueriesTests
{
    private static readonly DateTimeOffset Instant = new(2026, 8, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OperationallyEffectiveAtUsesHalfOpenIntervalAndExcludesDeletedEndpoints()
    {
        using var db = CreateDb();
        var assignments = new[]
        {
            Assignment(1, Instant.AddDays(-1), Instant),
            Assignment(2, Instant, Instant.AddDays(1)),
            Assignment(3, Instant.AddDays(-1), null),
            Assignment(4, Instant.AddDays(1), null),
            Assignment(5, Instant.AddDays(-1), null, isDeleted: true),
            Assignment(6, Instant.AddDays(-1), null),
            Assignment(7, Instant.AddDays(-1), null),
            Assignment(8, Instant.AddDays(-1), null),
            Assignment(9, Instant.AddDays(-1), null)
        };

        db.Persons.AddRange(assignments.Select(assignment => new Person
        {
            Id = assignment.Id,
            EmployeeNumber = $"EMP-{assignment.Id}",
            FirstName = "Persona",
            LastName = assignment.Id.ToString(),
            Email = $"persona-{assignment.Id}@example.test",
            IsDeleted = assignment.Id == 6
        }));
        db.OrganizationUnits.AddRange(assignments.Select(assignment => new OrganizationUnit
        {
            Id = assignment.Id,
            Code = $"OU-{assignment.Id}",
            Name = $"Unidad {assignment.Id}",
            OrganizationUnitTypeId = 1,
            IsDeleted = assignment.Id == 8
        }));
        db.Positions.AddRange(assignments.Select(assignment => new Position
        {
            Id = assignment.Id,
            Code = $"POS-{assignment.Id}",
            Name = $"Posición {assignment.Id}",
            IsDeleted = assignment.Id == 9
        }));
        db.OrganizationUnitPositions.AddRange(assignments.Select(assignment => new OrganizationUnitPosition
        {
            Id = assignment.Id,
            OrganizationUnitId = assignment.Id,
            PositionId = assignment.Id,
            IsDeleted = assignment.Id == 7
        }));
        db.PersonOrganizationalAssignments.AddRange(assignments);
        db.SaveChanges();

        var effectiveIds = db.PersonOrganizationalAssignments
            .IgnoreQueryFilters()
            .OperationallyEffectiveAt(db, Instant)
            .Select(x => x.Id)
            .ToArray();

        Assert.Equal(new long[] { 2, 3 }, effectiveIds);
    }

    [Fact]
    public void OperationallyEffectiveAtTranslatesAllPrincipalChecksToSql()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisPersonAssignmentQueryTranslation;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var sql = db.PersonOrganizationalAssignments
            .IgnoreQueryFilters()
            .OperationallyEffectiveAt(db, Instant)
            .ToQueryString();

        Assert.Contains("[sataxis].[Person]", sql, StringComparison.Ordinal);
        Assert.Contains("[sataxis].[OrganizationUnitPosition]", sql, StringComparison.Ordinal);
        Assert.Contains("[sataxis].[OrganizationUnit]", sql, StringComparison.Ordinal);
        Assert.Contains("[sataxis].[Position]", sql, StringComparison.Ordinal);
        Assert.Contains("[IsDeleted]", sql, StringComparison.Ordinal);
        Assert.Contains("[ValidFrom]", sql, StringComparison.Ordinal);
        Assert.Contains("[ValidTo]", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void OperationalConsumersUseTheSharedFilterAndHistoricalEndpointsKeepDeletedNames()
    {
        var consumers = new[]
        {
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Batch", "AccessImpactPopulationQuery.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationWorkbenchExpectedAccessResolver.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationWorkbenchOrganizationalPopulationResolver.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "FormalOrganizationRelationshipLifecycleService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "OrganizationTreeApplicationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonProfileApplicationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonWorkspaceQueryService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "EffectiveAccessCalculationService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "EnterpriseLookupService.cs"),
            Path.Combine("backend", "src", "SATAxis.Infrastructure", "Services", "ReportService.cs")
        };

        var root = FindRepositoryRoot();
        foreach (var consumer in consumers)
        {
            var source = File.ReadAllText(Path.Combine(root, consumer));
            Assert.Contains("OperationallyEffectiveAt(", source, StringComparison.Ordinal);
        }

        var agile = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs"));
        Assert.Contains("CurrentOperationalSqlPredicate", agile, StringComparison.Ordinal);

        var agileEnterprise = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Services", "AgileEnterpriseService.cs"));
        Assert.Contains("CurrentOperationalSqlPredicate", agileEnterprise, StringComparison.Ordinal);

        var platformReadStore = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Services", "PlatformOperationalReadStore.cs"));
        Assert.Contains("CurrentOperationalSqlPredicate", platformReadStore, StringComparison.Ordinal);
        Assert.Contains("person.IsDeleted=0", platformReadStore, StringComparison.Ordinal);

        var profile = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Operations", "PersonProfileApplicationService.cs"));
        Assert.Contains("|| unitPosition.IsDeleted", profile, StringComparison.Ordinal);
        Assert.Contains("&& !unitPosition.IsDeleted", profile, StringComparison.Ordinal);

        var workspace = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Operations", "PersonWorkspaceQueryService.cs"));
        Assert.Contains("|| pair.IsDeleted", workspace, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()", workspace, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, null, null, "Vigente")]
    [InlineData(1, null, null, "Programada")]
    [InlineData(-2, -1, null, "Vencida")]
    [InlineData(-2, -1, PersonOrganizationalAssignmentClosureReasons.Movement, "Finalizada")]
    public void TemporalStateComesFromValidityDatesAndClosureReason(
        int validFromDays,
        int? validToDays,
        string? closureReason,
        string expected
    )
    {
        var validFrom = Instant.AddDays(validFromDays);
        DateTimeOffset? validTo = validToDays.HasValue ? Instant.AddDays(validToDays.Value) : null;

        var state = PersonOrganizationalAssignmentQueries.GetTemporalState(validFrom, validTo, closureReason, Instant);

        Assert.Equal(expected, state);
    }

    private static PersonOrganizationalAssignment Assignment(
        long id,
        DateTimeOffset validFrom,
        DateTimeOffset? validTo,
        bool isDeleted = false
    )
    {
        return new()
        {
            Id = id,
            PersonId = id,
            OrganizationUnitPositionId = id,
            ValidFrom = validFrom,
            ValidTo = validTo,
            IsDeleted = isDeleted
        };
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"person-organizational-assignment-queries-{Guid.NewGuid():N}")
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
