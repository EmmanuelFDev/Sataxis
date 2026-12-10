using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationRunOverviewTests
{
    [Fact]
    public void OverviewSeparatesAccessesFromAccountFindingsAndKeepsFindingsOnIncompletePeople()
    {
        var evaluations = new[]
        {
            Evaluation("missing", 1, "TechnicalPermission", "Missing"),
            Evaluation("coverage", 1, "EvidenceCoverage", "NotEvaluable"),
            Evaluation("account", 2, "PlatformAccount", "Excess"),
            Evaluation("account-coverage", 2, "AccountDiscovery", "NotEvaluable"),
            Evaluation("compliant", 3, "TechnicalRole", "Compliant"),
            Evaluation("unknown", 1, "TechnicalPermission", "NotEvaluable"),
        };
        var people = People(evaluations, 1, 2, 3, 4);

        var result = CertificationRunOverviewProjector.Project(evaluations, people, []);

        Assert.Equal(4, result.TotalPeople);
        Assert.Equal(2, result.CertifiedPeople);
        Assert.Equal(2, result.PeopleWithFindings);
        Assert.Equal(2, result.CoverageIncompletePeople);
        Assert.Equal(1, result.NoApplicableAccessPeople);
        Assert.Equal(2, result.CompletelyEvaluatedPeople);
        Assert.Equal(3, result.TotalAccesses);
        Assert.Equal(2, result.EvaluatedAccesses);
        Assert.Equal(1, result.CompliantAccesses);
        Assert.Equal(1, result.AccessFindings);
        Assert.Equal(1, result.NotEvaluableAccesses);
        Assert.Equal(1, result.NonAccessFindings);
        Assert.DoesNotContain(result.IncidentGroups, group => group.Title == "Cuenta externa excedente");
        Assert.All(result.IncidentGroups, group => Assert.Equal("Error", group.Severity));
    }

    [Fact]
    public void DiscoveryIncidentGroupsCountUniquePeopleAndLinkedAccessesWithoutMergingConnectorsWithSameName()
    {
        var firstConnector = Guid.NewGuid();
        var secondConnector = Guid.NewGuid();
        var evaluations = new[]
        {
            Evaluation("discovery-1", 1, "AccountDiscovery", "NotEvaluable", firstConnector, discovery: true),
            Evaluation("access-1", 1, "TechnicalPermission", "NotEvaluable", firstConnector),
            Evaluation("access-2", 1, "TechnicalPermission", "NotEvaluable", firstConnector),
            Evaluation("discovery-2", 2, "AccountDiscovery", "NotEvaluable", firstConnector, discovery: true),
            Evaluation("access-3", 2, "TechnicalRole", "NotEvaluable", firstConnector),
            Evaluation("discovery-3", 3, "AccountDiscovery", "NotEvaluable", secondConnector, discovery: true),
        };

        var result = CertificationRunOverviewProjector.Project(evaluations, People(evaluations, 1, 2, 3), []);

        Assert.Equal(2, result.IncidentGroups.Count);
        var first = Assert.Single(result.IncidentGroups, group => group.ConnectorId == firstConnector);
        Assert.Equal(2, first.IncidentCount);
        Assert.Equal(2, first.AffectedPeople);
        Assert.Equal(3, first.KnownAffectedAccesses);
        var second = Assert.Single(result.IncidentGroups, group => group.ConnectorId == secondConnector);
        Assert.Equal(1, second.IncidentCount);
        Assert.Equal(0, second.KnownAffectedAccesses);
        Assert.Equal(3, result.TotalAccesses);
        Assert.Equal(3, result.CoverageIncompletePeople);
    }

    [Fact]
    public void SourceCountsUseFrozenCoverageInsteadOfAvailabilityOrWarningCountAlone()
    {
        var completeWithWarnings = Source("CompletedWithWarnings", 2, true);
        var partial = Source("CompletedWithWarnings", 2, false);
        var unavailable = Source("Failed", 0, false) with { ErrorCount = 1 };
        var withoutTargets = Source(CertificationEvidenceSourceEvaluator.NoTargets, 0, null)
            with { RunId = null, TargetAccountCount = 0 };

        var result = CertificationRunOverviewProjector.Project([], [], [completeWithWarnings, partial, unavailable, withoutTargets]);

        Assert.Equal(1, result.CompleteEvidenceSources);
        Assert.Equal(1, result.PartialEvidenceSources);
        Assert.Equal(1, result.UnavailableEvidenceSources);
        Assert.Equal(1, result.NotApplicableEvidenceSources);
        Assert.Equal(0, result.TotalPeople);
        Assert.Equal(0, result.TotalAccesses);
    }

    [Fact]
    public void IndependentCoverageIncidentDoesNotInventAnUnevaluableAccess()
    {
        var evaluations = new[]
        {
            Evaluation("compliant", 1, "TechnicalPermission", "Compliant"),
            Evaluation("discovery", 1, "AccountDiscovery", "NotEvaluable", Guid.NewGuid(), discovery: true),
        };
        var result = CertificationRunOverviewProjector.Project(evaluations, People(evaluations, 1), []);

        Assert.Equal(1, result.EvaluatedAccesses);
        Assert.Equal(1, result.CompliantAccesses);
        Assert.Equal(0, result.NotEvaluableAccesses);
        Assert.Equal(0, result.CertifiedPeople);
        Assert.Equal(1, result.CoverageIncompletePeople);
        Assert.Equal(0, Assert.Single(result.IncidentGroups).KnownAffectedAccesses);
    }

    [Fact]
    public void UnknownAndNotApplicableAccessesDoNotBecomeFindingsOrEvaluatedAccesses()
    {
        var evaluations = new[]
        {
            Evaluation("unknown", 1, "TechnicalPermission", "Unrecognized"),
            Evaluation("not-applicable", 2, "TechnicalRole", "NotApplicable"),
            Evaluation("unmapped", 3, "TechnicalPermission", "Unmapped"),
        };
        var result = CertificationRunOverviewProjector.Project(evaluations, People(evaluations, 1, 2, 3), []);
        Assert.Equal(3, result.TotalAccesses);
        Assert.Equal(1, result.NotApplicableAccesses);
        Assert.Equal(1, result.NotEvaluableAccesses);
        Assert.Equal(1, result.EvaluatedAccesses);
        Assert.Equal(1, result.AccessFindings);
        Assert.Equal(1, result.UnmappedAccesses);
        Assert.Equal(1, result.PeopleWithFindings);
        Assert.Equal(2, result.CompletelyEvaluatedPeople);
        Assert.Equal(1, result.CoverageIncompletePeople);
        Assert.Equal(1, result.CertifiedPeople);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoApplicablePersonCountsAsConformingAndCompletelyEvaluatedWithoutInventingAccesses(bool hasNotApplicableItem)
    {
        var evaluations = hasNotApplicableItem
            ? new[] { Evaluation("not-applicable", 1, "TechnicalPermission", "NotApplicable") }
            : Array.Empty<CertificationEvaluation>();
        var people = People(evaluations, 1);
        Assert.Equal(CertificationPersonResultStatuses.NoApplicableAccess, people[0].Metrics.Status);
        Assert.True(people[0].Metrics.EvidenceComplete);

        var result = CertificationRunOverviewProjector.Project(evaluations, people, []);

        Assert.Equal(1, result.TotalPeople);
        Assert.Equal(1, result.CompletelyEvaluatedPeople);
        Assert.Equal(1, result.NoApplicableAccessPeople);
        Assert.Equal(1, result.CertifiedPeople);
        Assert.Equal(0, result.PeopleWithFindings);
        Assert.Equal(0, result.EvaluatedAccesses);
        Assert.Equal(0, result.CompliantAccesses);
        Assert.Equal(0, result.CoverageIncompletePeople);
    }

    private static CertificationEvaluation Evaluation(string key, long person, string kind, string result,
        Guid? connector = null, bool discovery = false)
        => new(key, person, discovery ? null : person * 10, 1, 1, kind, null,
            discovery ? $"DISCOVERY_{connector:N}" : key, key, result, true, false, "Medium", "", "Evidencia histórica", [], [],
            PersonName: $"Persona {person}", AccountName: $"cuenta-{person}",
            EvaluationReasonCode: discovery ? "AccountDiscoveryCaptureUnavailable"
                : result == "NotEvaluable" ? CertificationEvaluationReasonCodes.MissingSourceEvidence : "",
            RecipientResolution: !discovery && connector.HasValue ? new CertificationRecipientResolutionSnapshot(
                "Resolved", "", Guid.NewGuid(), "APP", "Aplicación", connector.Value, "CONN", "Mismo nombre",
                1, Guid.NewGuid(), $"cuenta-{person}", "Resolved", $"externa-{person}", "Id", "") : null,
            ConnectorName: "Mismo nombre");

    [Fact]
    public void PersonWithoutApplicableAccessIsNotConformingWhenAccountHasFindingsOrCoverageIsIncomplete()
    {
        var evaluations = new[]
        {
            Evaluation("neutral-account", 1, "TechnicalPermission", "NotApplicable"),
            Evaluation("account-finding", 1, "PlatformAccount", "Excess"),
            Evaluation("neutral-coverage", 2, "TechnicalPermission", "NotApplicable"),
            Evaluation("coverage-incident", 2, "AccountDiscovery", "NotEvaluable", Guid.NewGuid(), discovery: true),
        };
        var result = CertificationRunOverviewProjector.Project(evaluations, People(evaluations, 1, 2, 3), []);
        Assert.Equal(3, result.TotalPeople);
        Assert.Equal(1, result.CertifiedPeople);
        Assert.Equal(1, result.NoApplicableAccessPeople);
        Assert.Equal(1, result.PeopleWithFindings);
        Assert.Equal(1, result.CoverageIncompletePeople);
        Assert.Equal(2, result.CompletelyEvaluatedPeople);
        Assert.Equal(1, result.CompletelyEvaluatedPeople - result.CertifiedPeople);
        Assert.Equal(result.TotalPeople, result.CompletelyEvaluatedPeople + result.CoverageIncompletePeople);
        Assert.Equal(0, result.EvaluatedAccesses);
        Assert.Equal(0, result.CompliantAccesses);
    }

    [Fact]
    public void ConfirmedExternalAccountAbsenceRemainsAnAccountFindingWithoutDuplicatingAnIncident()
    {
        var evaluation = Evaluation("absent-account", 1, "PlatformAccount", "Missing", Guid.NewGuid())
            with { EvaluationReasonCode = CertificationEvaluationReasonCodes.ExternalAccountAbsent };
        var result = CertificationRunOverviewProjector.Project([evaluation], People([evaluation], 1), []);
        Assert.Equal(0, result.AccessFindings);
        Assert.Equal(1, result.NonAccessFindings);
        Assert.Equal(1, result.PeopleWithFindings);
        Assert.Equal(1, result.CoverageIncompletePeople);
        Assert.Empty(result.IncidentGroups);
    }

    private static CertificationPersonResult[] People(CertificationEvaluation[] evaluations, params long[] people)
        => people.Select(person => new CertificationPersonResult(
            new CertificationPersonContextSnapshot(person, Guid.NewGuid(), null, $"Persona {person}", "",
                DateTimeOffset.UtcNow, [], [], []),
            CertificationPersonResultSemantics.Consolidate(evaluations.Where(item => item.PersonId == person)
                .Select(item => new CertificationPersonAccessOutcome(item.AccessComparisonResult, item.EvaluationReasonCode, item.AccessKind))), true)).ToArray();

    private static CertificationEvidenceSourceResult Source(string status, int warnings, bool? complete)
        => new(Guid.NewGuid(), "CONN", "Conector", "SqlServer", status, Guid.NewGuid(), 10, 10, 0, warnings,
            DateTimeOffset.UtcNow, "Evidencia congelada", AbsenceEvidenceComplete: complete);
}
