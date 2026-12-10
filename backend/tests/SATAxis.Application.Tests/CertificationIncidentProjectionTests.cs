using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed class CertificationIncidentProjectionTests
{
    private static readonly Guid Connector = Guid.Parse("40501d39-522b-5408-8502-d7a70ab5f7e5");

    [Fact]
    public void DiscoveryIncidentsUseOnlyTheFrozenApplicationsOfTheirExactConnector()
    {
        var discovery = Recipient(1, null) with
        {
            AccessKind = "AccountDiscovery", BusinessApplicationId = null, ApplicationName = "", RecipientResolution = null,
            AccessCode = $"DISCOVERY_{Connector:N}", EvaluationReasonCode = "AccountDiscoveryIncomplete"
        };
        CertificationHierarchyTechnicalApplication[] scope = [
            new(1, "SAP", "SAP", 10, "COMM", "Gestión Comercial histórica", [Connector]),
            new(1, "SAP", "SAP", 11, "PAY", "Pagos", [Connector]),
            new(1, "SAP", "SAP", 12, "OTHER", "Otra Aplicación", [Guid.NewGuid()]),
            new(2, "SQL", "SQL", 10, "COMM", "Gestión Comercial histórica", [Connector])
        ];
        var incident = Assert.Single(CertificationRunIncidentProjector.Project([discovery], [], scopeApplications: scope));
        Assert.Equal(new[] { "Gestión Comercial histórica", "Pagos" }, incident.Incident.Applications);
        Assert.Equal(0, incident.Incident.AffectedAccessCount);
        Assert.Equal(Assert.Single(CertificationPersonIncidentProjector.Project([discovery])).Id, incident.Id);
        Assert.Empty(Assert.Single(CertificationPersonIncidentProjector.Project([discovery])).Applications);
    }

    [Fact]
    public void ExpectedAndObservedRecipientRowsShareOneCauseAndRetainEveryAffectedAccess()
    {
        var first = Recipient(88, null);
        var observed = first with { CanonicalKey = "observed", AccountId = 163, Expected = false, Observed = true,
            CertificationItemId = Guid.NewGuid(), RecipientResolution = first.RecipientResolution! with
            { AccountId = Guid.NewGuid(), AccountName = "jmartinezsql" } };
        var otherPerson = Recipient(149, null);
        var otherObserved = otherPerson with { CanonicalKey = "other-observed", AccountId = 285,
            Expected = false, Observed = true, CertificationItemId = Guid.NewGuid() };
        var evidence = Enumerable.Range(0, 12).Select(index => otherPerson with
        {
            CanonicalKey = $"ad-{index}", AccountId = 284, BusinessApplicationId = index + 10,
            CertificationItemId = Guid.NewGuid(), EvaluationReasonCode = "MissingSourceEvidence",
            RecipientResolution = otherPerson.RecipientResolution! with { ConnectorId = Guid.Empty, RelatedDeviationId = null }
        });
        var evaluations = new[] { first, observed, otherPerson, otherObserved }.Concat(evidence).ToArray();
        var incidents = CertificationRunIncidentProjector.Project(evaluations, []);
        Assert.Equal(3, incidents.Count);
        Assert.Equal(new[] { 2, 2, 12 }, incidents.Select(row => row.Incident.AffectedAccessCount).Order().ToArray());
        Assert.Equal(16, incidents.SelectMany(row => row.ItemIds).Distinct().Count());
        Assert.Equal(3, CertificationRunOverviewProjector.Project(evaluations, [], []).IncidentGroups.Sum(group => group.IncidentCount));
        Assert.Equal(3, CertificationPersonIncidentProjector.Project(evaluations).Count);
        Assert.Equal(CertificationPersonIncidentProjector.IncidentId(first), CertificationPersonIncidentProjector.IncidentId(observed));
        Assert.Equal(incidents.Select(row => row.Id), CertificationRunIncidentProjector.Project(evaluations.Reverse().ToArray(), []).Select(row => row.Id));
        Assert.All(incidents, row => Assert.NotEmpty(row.NextStep));
    }

    [Fact]
    public void RecipientGroupingKeepsDifferentPeopleApplicationsConnectorsAndReasonsSeparate()
    {
        var original = Recipient(1, null);
        var rows = new[] { original, original with { PersonId = 2 }, original with { BusinessApplicationId = 2 },
            original with { RecipientResolution = original.RecipientResolution! with { ConnectorId = Guid.NewGuid() } },
            original with { EvaluationReasonCode = "AmbiguousRecipientAccount" } };
        Assert.Equal(5, CertificationPersonIncidentProjector.Project(rows).Count);
    }

    [Fact]
    public void UnattributedEvaluationProblemsRemainVisibleAndDoNotCollapseIntoOneIncident()
    {
        var first = Recipient(1, 10) with { PersonId = null, AccessKind = "PlatformAccount",
            AccessComparisonResult = "NotEvaluable", EvaluationReasonCode = "UnverifiedExternalIdentity", RecipientResolution = null };
        var second = first with { AccountId = 11, CanonicalKey = "second" };
        var incidents = CertificationRunIncidentProjector.Project([first, second], []);
        Assert.Equal(2, incidents.Count);
        Assert.All(incidents, row => Assert.Null(row.PersonId));
        Assert.Equal(2, CertificationRunOverviewProjector.Project([first, second], [], []).IncidentGroups.Sum(group => group.IncidentCount));
        Assert.Equal(0, CertificationRunOverviewProjector.Project([first, second], [], []).IncidentGroups.Sum(group => group.AffectedPeople));
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("Excess")]
    [InlineData("Forbidden")]
    [InlineData("Orphan")]
    [InlineData("Unmapped")]
    public void ConfirmedAccountFindingsAreNotEvaluationIncidents(string result)
    {
        var finding = Recipient(1, 10) with { AccessKind = "PlatformAccount",
            AccessComparisonResult = result, EvaluationReasonCode = "", RecipientResolution = null };
        var problem = Recipient(2, null);
        var rows = new[] { finding, problem };
        Assert.Null(CertificationPersonIncidentProjector.IncidentId(finding, rows));
        var incident = Assert.Single(CertificationRunIncidentProjector.Project(rows, []));
        Assert.Equal(problem.CertificationItemId, Assert.Single(incident.ItemIds));
        Assert.Equal("MissingRecipientAccount", incident.Incident.ReasonCode);
        var overview = CertificationRunOverviewProjector.Project(rows, [], []);
        Assert.Equal(1, overview.NonAccessFindings);
        Assert.Equal(0, overview.AccessFindings);
        Assert.Equal(1, overview.TotalAccesses);
        Assert.Equal(1, overview.IncidentGroups.Sum(group => group.IncidentCount));
    }

    [Fact]
    public void DiscoveryAndItsUnavailableAccessesKeepOneCauseWithoutDependingOnPlatformNameEnrichment()
    {
        var access = Recipient(1, 10) with { EvaluationReasonCode = "MissingSourceEvidence" };
        var discovery = access with { CanonicalKey = "discovery", AccessKind = "AccountDiscovery",
            AccountId = null, TechnicalPlatformId = null, RecipientResolution = null,
            AccessCode = $"DISCOVERY_{Connector:N}", EvaluationReasonCode = "AccountDiscoveryDependencyChanged" };
        var beforeEnrichment = Assert.Single(CertificationRunIncidentProjector.Project([access, discovery], []));
        var afterEnrichment = Assert.Single(CertificationRunIncidentProjector.Project(
            [access, discovery with { TechnicalPlatformId = access.TechnicalPlatformId }], []));
        Assert.Equal(beforeEnrichment.Id, afterEnrichment.Id);
        Assert.Equal(1, beforeEnrichment.Incident.AffectedAccessCount);
        Assert.Equal("AccountDiscoveryDependencyChanged", beforeEnrichment.Incident.ReasonCode);
    }

    [Fact]
    public void HistoricalPersonAndRelatedCaseAreKeptInIncidentDetail()
    {
        var evaluation = Recipient(1, null);
        var context = new CertificationPersonContextSnapshot(1, Guid.NewGuid(), null, "Nombre histórico", "L-1",
            DateTimeOffset.UtcNow, [], [], []);
        var person = new CertificationPersonResult(context, CertificationPersonResultSemantics.Consolidate(["NotEvaluable"]), true);
        var incident = Assert.Single(CertificationRunIncidentProjector.Project([evaluation], [person]));
        Assert.Equal(context.PersonPublicId, incident.PersonId);
        Assert.Equal("Nombre histórico", incident.PersonName);
        Assert.Equal(evaluation.RecipientResolution!.RelatedDeviationId, Assert.Single(incident.RelatedDeviationIds));
        Assert.Equal(evaluation.CertificationItemId, Assert.Single(incident.ItemIds));
    }

    private static CertificationEvaluation Recipient(long person, long? account)
        => new($"recipient-{person}", person, account, 1, 1, "TechnicalPermission", 1, "EXPORT", "Exportación",
            "NotEvaluable", true, false, "Medium", "", "Cuenta receptora sin definir", [], [],
            PersonName: $"Persona {person}", ApplicationName: "Gestión Comercial", CertificationItemId: Guid.NewGuid(),
            EvaluationReasonCode: "MissingRecipientAccount", RecipientResolution: new("Missing", "MissingRecipientAccount",
                Guid.NewGuid(), "APP", "Gestión Comercial", Connector, "SQL", "SQL Gestión Comercial", 0,
                null, "", "", "", "", "", Guid.NewGuid()));
}
