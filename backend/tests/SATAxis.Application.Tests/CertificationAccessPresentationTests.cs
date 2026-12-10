using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationAccessPresentationTests
{
    [Theory]
    [InlineData("Administrador", "SATCS_ADMIN", "Administrador (SATCS_ADMIN)")]
    [InlineData(" SATCS_ADMIN ", "SATCS_ADMIN", "SATCS_ADMIN")]
    [InlineData("Admin", "ADMIN", "Admin (ADMIN)")]
    [InlineData("", "SATCS_ADMIN", "SATCS_ADMIN")]
    [InlineData("Administrador", "", "Administrador")]
    [InlineData(null, null, "Acceso sin nombre")]
    public void FormatsAvailableNameAndCodeWithoutDuplicatingThem(string? name, string? code, string expected)
        => Assert.Equal(expected, CertificationAccessLabel.Format(name, code));

    [Theory]
    [InlineData("TechnicalPermission")]
    [InlineData("TechnicalRole")]
    public void FindingsUseTheFrozenAccessIdentityEvenWhenTheCatalogHasChanged(string kind)
    {
        var item = new CertificationItem
        {
            Id = 1, AccessKind = kind, AccessCode = "SATCS_ADMIN", AccessDisplayName = "Administrador histórico",
            TechnicalRoleId = kind == "TechnicalRole" ? 2 : null,
            TechnicalPermissionId = kind == "TechnicalPermission" ? 2 : null,
            AccessComparisonResult = "Excess", EvaluationExplanation = "Explicación conservada"
        };
        var views = CertificationRunItemViewProjector.Project(new CertificationRunItemProjectionSource
        {
            Run = new CertificationCampaignRun(), Items = [item],
            AccessDeviations = [new AccessDeviation { CertificationItemId = item.Id, Description = item.EvaluationExplanation }],
            AccessRemediationTasks = [], Persons = new Dictionary<long, Person>(), Accounts = new Dictionary<long, Account>(),
            TechnicalPlatforms = new Dictionary<long, TechnicalPlatform>(), Applications = new Dictionary<long, BusinessApplication>(),
            Roles = new Dictionary<long, TechnicalRole> { [2] = new() { Name = "Rol renombrado", Code = "CODIGO_NUEVO" } },
            Permissions = new Dictionary<long, TechnicalPermission> { [2] = new() { Name = "Permiso renombrado", Code = "CODIGO_NUEVO" } },
            TechnicalScopeApplications = [], PersonResults = []
        });

        var finding = Assert.Single(views.Deviations);
        Assert.Equal("Administrador histórico", finding.AccessDisplayName);
        Assert.Equal("SATCS_ADMIN", finding.AccessCode);
        Assert.Equal("Explicación conservada", finding.Description);
        Assert.Equal("Explicación conservada", item.EvaluationExplanation);
    }

    [Fact]
    public void FindingExposesTheApplicationPublicIdentifierUsedByCanonicalSelectors()
    {
        var applicationPublicId = Guid.NewGuid();
        var item = new CertificationItem
        {
            Id = 1,
            BusinessApplicationId = 10,
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            AccessComparisonResult = CertificationAccessComparisonResults.Excess,
        };
        var views = CertificationRunItemViewProjector.Project(new CertificationRunItemProjectionSource
        {
            Run = new CertificationCampaignRun(),
            Items = [item],
            AccessDeviations = [new AccessDeviation { CertificationItemId = item.Id }],
            AccessRemediationTasks = [],
            Persons = new Dictionary<long, Person>(),
            Accounts = new Dictionary<long, Account>(),
            TechnicalPlatforms = new Dictionary<long, TechnicalPlatform>(),
            Applications = new Dictionary<long, BusinessApplication>
            {
                [10] = new() { PublicId = applicationPublicId, Name = "Aplicación" },
            },
            Roles = new Dictionary<long, TechnicalRole>(),
            Permissions = new Dictionary<long, TechnicalPermission>(),
            TechnicalScopeApplications = [],
            PersonResults = [],
        });

        Assert.Equal(applicationPublicId, Assert.Single(views.Deviations).BusinessApplicationPublicId);
    }

    [Fact]
    public void HistoricalDiscoveryCoverageUsesOnlyTheExactConnectorAndApplicationFromTheRunSnapshot()
    {
        var connectorId = Guid.NewGuid();
        var otherConnectorId = Guid.NewGuid();
        var personId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var matching = new CertificationItem
        {
            Id = 1, AccessKind = CertificationAccessKinds.AccountDiscovery,
            CanonicalAccessKey = $"AccountDiscovery|{personId}|{connectorId}|{applicationId}",
            BusinessApplicationId = 10, AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable
        };
        var unrelated = new CertificationItem
        {
            Id = 2, AccessKind = CertificationAccessKinds.AccountDiscovery,
            CanonicalAccessKey = $"AccountDiscovery|{personId}|{otherConnectorId}|{applicationId}",
            BusinessApplicationId = 10, AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable
        };
        var views = CertificationRunItemViewProjector.Project(new CertificationRunItemProjectionSource
        {
            Run = new CertificationCampaignRun(), Items = [matching, unrelated],
            AccessDeviations = [], AccessRemediationTasks = [],
            Persons = new Dictionary<long, Person>(), Accounts = new Dictionary<long, Account>(),
            TechnicalPlatforms = new Dictionary<long, TechnicalPlatform>(), Applications = new Dictionary<long, BusinessApplication>(),
            Roles = new Dictionary<long, TechnicalRole>(), Permissions = new Dictionary<long, TechnicalPermission>(),
            TechnicalScopeApplications = CertificationHierarchySnapshotReader.ReadTechnicalApplications(
                JsonSerializer.Serialize(new { technicalScopeApplications = new[]
                {
                    new CertificationHierarchyTechnicalApplication(1, "AD", "Windows AD", 10, "APP", "Aplicación", [connectorId]),
                    new CertificationHierarchyTechnicalApplication(2, "SQL", "SQL Server", 10, "APP", "Aplicación", [Guid.NewGuid()])
                } })),
            PersonResults = []
        });

        Assert.Equal(1, views.Evaluations[0].TechnicalPlatformId);
        Assert.Equal("Windows AD", views.Evaluations[0].TechnicalPlatformName);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, views.Evaluations[0].AccessComparisonResult);
        Assert.Null(views.Evaluations[1].TechnicalPlatformId);
        Assert.Null(matching.TechnicalPlatformId);
    }

    [Fact]
    public void EvidenceTitleIncludesBothTheAccessNameAndCode()
    {
        var items = CertificationEvidencePackageContentBuilder.BuildItems(1,
            new CertificationCampaign(), new CertificationCampaignRun(),
            new CertificationEvidencePreparationResult(true, DateTimeOffset.UtcNow, [], [], []),
            [new CertificationItem { SequenceNumber = 1, AccessKind = "TechnicalPermission", AccessDisplayName = "Administrador", AccessCode = "SATCS_ADMIN" }]);

        var access = Assert.Single(items.Where(x => x.EvidenceType == "CertificationItem"));
        Assert.Equal("Ítem 1: Administrador (SATCS_ADMIN)", access.Name);
        Assert.Contains("SATCS_ADMIN", access.EvidenceJson);
    }
}
