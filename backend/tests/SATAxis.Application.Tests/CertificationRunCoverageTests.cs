using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationRunCoverageTests
{
    [Fact]
    public void CoverageKeepsTheFrozenPopulationAndSeparatesAccessesAccountsAndEvidence()
    {
        var evaluations = new[]
        {
            Evaluation("ok", 1, "TechnicalRole", "Compliant"),
            Evaluation("finding", 1, "TechnicalPermission", "Missing"),
            Evaluation("account", 1, "PlatformAccount", "Excess"),
            Evaluation("neutral", 2, "TechnicalPermission", "NotApplicable"),
            Evaluation("unknown", 3, "TechnicalPermission", "NotEvaluable"),
            Evaluation("coverage", 3, "EvidenceCoverage", "NotEvaluable"),
        };
        var people = People(evaluations, 1, 2, 3, 4);
        var coverage = CertificationRunCoverageProjector.Project(evaluations, people, [Application(10)]);
        foreach (var row in new[] { Assert.Single(coverage.Platforms), Assert.Single(coverage.OrganizationUnits) })
        {
            Assert.Equal(4, row.People);
            Assert.Equal(3, row.CompletelyEvaluatedPeople);
            Assert.Equal(1, row.CoverageIncompletePeople);
            Assert.Equal(3, row.ApplicableAccesses);
            Assert.Equal(2, row.EvaluatedAccesses);
            Assert.Equal(1, row.CompliantAccesses);
            Assert.Equal(1, row.NotEvaluableAccesses);
            Assert.Equal(1, row.AccessFindings);
            Assert.Equal(1, row.AccountFindings);
        }
        Assert.Equal("Unidad histórica", coverage.OrganizationUnits[0].Label);
        var overview = CertificationRunOverviewProjector.Project(evaluations, people, []);
        Assert.Equal(overview.CompletelyEvaluatedPeople, coverage.OrganizationUnits.Sum(row => row.CompletelyEvaluatedPeople));
        Assert.Equal(overview.TotalAccesses - overview.NotApplicableAccesses, coverage.Platforms.Sum(row => row.ApplicableAccesses));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Unrecognized")]
    public void UnknownResultsNeverIncreaseEvaluationOrConformity(string result)
    {
        var evaluations = new[] { Evaluation("unknown", 1, "TechnicalPermission", result) };
        var row = Assert.Single(CertificationRunCoverageProjector.Project(evaluations, People(evaluations, 1), [Application(10)]).Platforms);
        Assert.Equal(0, row.CompletelyEvaluatedPeople);
        Assert.Equal(1, row.CoverageIncompletePeople);
        Assert.Equal(1, row.ApplicableAccesses);
        Assert.Equal(0, row.EvaluatedAccesses);
        Assert.Equal(0, row.CompliantAccesses);
        Assert.Equal(1, row.NotEvaluableAccesses);
        Assert.Equal(0, row.AccessFindings);
    }

    [Fact]
    public void CompletePeopleWithoutApplicableAccessDoNotInventEvaluatedAccesses()
    {
        var people = People([], 1, 2);
        var coverage = CertificationRunCoverageProjector.Project([], people, [Application(10)]);
        var row = Assert.Single(coverage.Platforms);
        Assert.Equal(2, row.People);
        Assert.Equal(2, row.CompletelyEvaluatedPeople);
        Assert.Equal(0, row.CoverageIncompletePeople);
        Assert.Equal(0, row.ApplicableAccesses);
        Assert.Equal(0, row.EvaluatedAccesses);
        Assert.Equal(0, row.CompliantAccesses);
    }

    [Fact]
    public void PlatformCoverageUsesOnlyItsEvidenceAndDoesNotSpreadAnotherPlatformsFailure()
    {
        var evaluations = new[]
        {
            Evaluation("ok", 1, "TechnicalPermission", "Compliant"),
            Evaluation("discovery", 1, "AccountDiscovery", "NotEvaluable") with { TechnicalPlatformId = 11 },
        };
        var coverage = CertificationRunCoverageProjector.Project(evaluations, People(evaluations, 1), [Application(10), Application(11)]);
        var available = Assert.Single(coverage.Platforms, row => row.Id == "platform:10");
        var incomplete = Assert.Single(coverage.Platforms, row => row.Id == "platform:11");
        Assert.Equal(1, available.CompletelyEvaluatedPeople);
        Assert.Equal(0, available.CoverageIncompletePeople);
        Assert.Equal(0, incomplete.CompletelyEvaluatedPeople);
        Assert.Equal(1, incomplete.CoverageIncompletePeople);
        Assert.True(incomplete.HasIncompleteEvidence);
        Assert.Equal(0, incomplete.ApplicableAccesses);
        Assert.Equal(1, Assert.Single(coverage.OrganizationUnits).CoverageIncompletePeople);
    }

    [Fact]
    public void UnownedCoverageIncidentDoesNotAccreditAbsenceOfAccesses()
    {
        var evaluation = Evaluation("discovery", null, "AccountDiscovery", "NotEvaluable");
        var coverage = CertificationRunCoverageProjector.Project([evaluation], [], [Application(10)]);
        Assert.All(new[] { Assert.Single(coverage.Platforms), Assert.Single(coverage.OrganizationUnits) }, row =>
        {
            Assert.True(row.HasIncompleteEvidence);
            Assert.Equal(0, row.ApplicableAccesses);
            Assert.Equal(0, row.EvaluatedAccesses);
            Assert.Equal(0, row.AccessFindings);
        });
    }

    [Fact]
    public void UnownedAccessesRemainVisibleAndIdenticalNamesDoNotMergeIds()
    {
        var evaluations = new[] { Evaluation("orphan", null, "TechnicalPermission", "Orphan") };
        var row = Assert.Single(CertificationRunCoverageProjector.Project(evaluations, [], [Application(10)]).OrganizationUnits);
        Assert.Equal(0, row.People);
        Assert.Equal(0, row.CompletelyEvaluatedPeople);
        Assert.Equal(1, row.AccessFindings);
        Assert.Equal(1, row.EvaluatedAccesses);
        var people = People([], 1, 2);
        people[1] = people[1] with { Person = people[1].Person with { FormalAssignments = [Assignment(43)] } };
        var coverage = CertificationRunCoverageProjector.Project([], people, [Application(10), Application(11)]);
        Assert.Equal(2, coverage.Platforms.Count);
        Assert.Equal(2, coverage.OrganizationUnits.Count);
        Assert.All(coverage.OrganizationUnits, unit => Assert.Equal(1, unit.People));
        Assert.All(coverage.Platforms, platform => Assert.Equal(2, platform.People));
    }

    private static CertificationEvaluation Evaluation(string key, long? person, string kind, string result)
        => new(key, person, null, 10, 20, kind, null, key, key, result, true, false, "Medium", "", "", [], [],
            TechnicalPlatformName: "Plataforma histórica", OrganizationUnitName: "Nombre actual ignorado");

    private static CertificationPersonResult[] People(CertificationEvaluation[] evaluations, params long[] ids)
        => ids.Select(id => new CertificationPersonResult(
            new CertificationPersonContextSnapshot(id, Guid.NewGuid(), null, "Mismo nombre", "Mismo legajo",
                DateTimeOffset.UtcNow, [Assignment(42)], [], []),
            CertificationPersonResultSemantics.Consolidate(evaluations.Where(item => item.PersonId == id)
                .Select(item => new CertificationPersonAccessOutcome(item.AccessComparisonResult, item.EvaluationReasonCode, item.AccessKind))), true)).ToArray();

    private static CertificationFormalAssignmentContext Assignment(long unit)
        => new(1, true, 1, "POS", "Posición", [new(unit, "UNI", "Unidad histórica")]);

    private static CertificationHierarchyTechnicalApplication Application(long platform)
        => new(platform, "PLAT", "Plataforma histórica", platform * 2, "APP", "Aplicación histórica", []);
}
