using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationHierarchyProjectionTests
{
    [Fact]
    public void PublicHierarchyContractsDoNotExposeInternalNumericIdentifiers()
    {
        Assert.Null(typeof(CertificationHierarchyNodeView).GetProperty("EntityId"));
        Assert.Null(typeof(CertificationHierarchyPersonView).GetProperty("PersonId"));
        Assert.NotNull(typeof(CertificationHierarchyPersonView).GetProperty("Id"));
        Assert.Null(typeof(CertificationHierarchyPersonView).GetProperty("PublicId"));
        Assert.Null(typeof(CertificationHierarchyAccessView).GetProperty("AccountId"));
        Assert.Null(typeof(CertificationHierarchyAccessView).GetProperty("AccessId"));
        Assert.Null(typeof(CertificationHierarchyAccessView).GetProperty("TechnicalPlatformId"));
        Assert.Null(typeof(CertificationHierarchyAccessView).GetProperty("BusinessApplicationId"));
        Assert.NotNull(typeof(CertificationHierarchyAccessView).GetProperty("CertificationItemId"));
        Assert.Null(typeof(CertificationHierarchyPersonRouteView).GetProperty("PersonId"));
        Assert.NotNull(typeof(CertificationHierarchyPersonRouteView).GetProperty("PersonPublicId"));
    }

    [Fact]
    public void PagesChildrenWithFullSubtreeStatisticsAndSeparatesOrphanAccounts()
    {
        var connectorId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var anaItemId = Guid.NewGuid();
        var people = new[]
        {
            PersonResult(
                1,
                "Ana Pérez",
                new CertificationFormalAssignmentContext(
                    101,
                    true,
                    201,
                    "CAJ",
                    "Cajero",
                    new[] { new CertificationOrganizationUnitSegment(301, "COM", "Comercial") }),
                new CertificationLaborRoleContext(
                    401,
                    "OPER",
                    "Operador",
                    new[] { new CertificationLaborRoleOrigin(CertificationLaborRoleOriginTypes.Position, 201, "Cajero") })),
            PersonResult(
                2,
                "Bruno Díaz",
                null,
                new CertificationLaborRoleContext(
                    402,
                    "AUD",
                    "Auditor adicional",
                    new[] { new CertificationLaborRoleOrigin(CertificationLaborRoleOriginTypes.Additional, 402, "Asignación directa") }))
        };
        var applications = new[]
        {
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 20, "ALFA", "Aplicación Alfa", new[] { connectorId }),
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 21, "BETA", "Aplicación Beta", new[] { connectorId })
        };
        var evaluations = new[]
        {
            Evaluation("ana-alfa", 1, 1001, "ana", 10, 20, "Aplicación Alfa", CertificationAccessComparisonResults.Compliant, anaItemId),
            Evaluation("bruno-alfa", 2, 1002, "bruno", 10, 20, "Aplicación Alfa", CertificationAccessComparisonResults.Excess),
            Evaluation("fuera-alcance", 1, 1001, "ana", 10, 99, "Aplicación fuera del alcance", CertificationAccessComparisonResults.Excess),
            Evaluation("cuenta-huerfana", null, 1999, "svc_sin_persona", 10, 20, "Nombre vigente posterior", CertificationAccessComparisonResults.Orphan)
        };
        var evidence = new[] { Evidence(connectorId, available: true) };

        var roots = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(PageSize: 1),
            evaluations,
            people,
            applications,
            evidence);

        var platform = Assert.Single(roots.Items);
        Assert.Equal(2, platform.Statistics.People);
        Assert.Equal(1, platform.Statistics.Ok);
        Assert.Equal(1, platform.Statistics.Deviation);
        Assert.Equal(2, platform.Statistics.Accesses);
        Assert.Equal(1, roots.TotalCount);

        var firstApplicationsPage = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(platform.Key, 1, 1),
            evaluations,
            people,
            applications,
            evidence);
        Assert.Equal(2, firstApplicationsPage.TotalCount);
        var firstApplication = Assert.Single(firstApplicationsPage.Items);
        Assert.Equal("Aplicación Alfa", firstApplication.Name);
        Assert.Equal(2, firstApplication.Statistics.People);
        Assert.Equal(2, firstApplication.Statistics.Accesses);

        var organizationNodes = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(firstApplication.Key, 1, 50),
            evaluations,
            people,
            applications,
            evidence);
        Assert.Contains(organizationNodes.Items, node => node.Name == "Comercial");
        Assert.Contains(organizationNodes.Items, node =>
            node.Name == "Fuera de la jerarquía organizacional"
            && node.IsAdditionalLaborRoleGroup);
        var commercial = organizationNodes.Items.Single(node => node.Name == "Comercial");
        var positions = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(commercial.Key),
            evaluations,
            people,
            applications,
            evidence);
        var roles = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(Assert.Single(positions.Items).Key),
            evaluations,
            people,
            applications,
            evidence);
        var personNodes = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(Assert.Single(roles.Items).Key),
            evaluations,
            people,
            applications,
            evidence);
        var anaNode = Assert.Single(personNodes.Items);
        var anaDetail = CertificationHierarchyProjection.BuildPersonAccessDetail(
            runId,
            anaNode.Key,
            people[0].Person.PersonPublicId,
            evaluations,
            people,
            applications,
            evidence);

        var resolvedAnaDetail = Assert.IsType<CertificationHierarchyPersonAccessDetail>(anaDetail);
        Assert.Equal("Windows AD", resolvedAnaDetail.TechnicalPlatformName);
        Assert.Equal("Aplicación Alfa", resolvedAnaDetail.ApplicationName);
        var anaAccess = Assert.Single(resolvedAnaDetail.Accesses);
        Assert.Equal("ana", anaAccess.AccountName);
        Assert.Equal(CertificationAccessComparisonResults.Compliant, anaAccess.AccessComparisonResult);
        Assert.Equal(anaItemId, anaAccess.CertificationItemId);
        Assert.Null(CertificationHierarchyProjection.BuildPersonAccessDetail(
            runId,
            anaNode.Key,
            people[1].Person.PersonPublicId,
            evaluations,
            people,
            applications,
            evidence));

        var orphanPage = CertificationHierarchyProjection.BuildOrphanAccountPage(
            runId,
            1,
            25,
            evaluations,
            applications);
        var orphan = Assert.Single(orphanPage.Items);
        Assert.Equal("svc_sin_persona", orphan.AccountName);
        Assert.Equal("Aplicación Alfa", orphan.ApplicationName);
        Assert.Equal(CertificationHierarchyPersonStates.Deviation, orphan.State);
        Assert.Equal(1, orphan.Accesses);
        Assert.Equal(1, orphan.Findings);
    }

    [Fact]
    public void SearchesEveryPersonRouteWithAccentInsensitiveMatchingAndFrozenScope()
    {
        var connectorId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var people = new[] { PersonResult(1, "Ána Pérez", null, null) };
        var applications = new[]
        {
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 20, "ALFA", "Aplicación Alfa", new[] { connectorId }),
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 21, "BETA", "Aplicación Beta", new[] { connectorId })
        };
        var evaluations = new[]
        {
            Evaluation("ana-alfa", 1, 1001, "ana.ad", 10, 20, "Aplicación Alfa", CertificationAccessComparisonResults.Compliant),
            Evaluation("fuera-alcance", 1, 1001, "cuenta.fuera", 10, 99, "Aplicación fuera del alcance", CertificationAccessComparisonResults.Excess)
        };
        var evidence = new[] { Evidence(connectorId, available: true) };

        var firstPage = CertificationHierarchyProjection.SearchPersonRoutes(
            runId,
            "ana",
            1,
            1,
            evaluations,
            people,
            applications,
            evidence);
        var secondPage = CertificationHierarchyProjection.SearchPersonRoutes(
            runId,
            "LEG-1",
            2,
            1,
            evaluations,
            people,
            applications,
            evidence);
        var accountSearch = CertificationHierarchyProjection.SearchPersonRoutes(
            runId,
            "ana.ad",
            1,
            25,
            evaluations,
            people,
            applications,
            evidence);
        var reversedNameSearch = CertificationHierarchyProjection.SearchPersonRoutes(
            runId, "Perez Ana", 1, 25, evaluations, people, applications, evidence);

        Assert.Equal(2, firstPage.TotalCount);
        Assert.Equal(2, reversedNameSearch.TotalCount);
        Assert.Equal(2, secondPage.TotalCount);
        Assert.NotEqual(Assert.Single(firstPage.Items).RouteKey, Assert.Single(secondPage.Items).RouteKey);
        Assert.Equal(
            new[]
            {
                CertificationHierarchyNodeTypes.TechnicalPlatform,
                CertificationHierarchyNodeTypes.Application,
                CertificationHierarchyNodeTypes.OrganizationUnit,
                CertificationHierarchyNodeTypes.Position,
                CertificationHierarchyNodeTypes.LaborRole,
                CertificationHierarchyNodeTypes.Person
            },
            firstPage.Items[0].Path.Select(node => node.Type));
        var accountRoute = Assert.Single(accountSearch.Items);
        Assert.Equal("Aplicación Alfa", accountRoute.Path.Single(node => node.Type == CertificationHierarchyNodeTypes.Application).Name);
        Assert.DoesNotContain(accountRoute.Path, node => node.Name == "Aplicación fuera del alcance");
    }

    [Fact]
    public void EmptyApplicationDoesNotAttributeConnectorFailureWithoutAnAffectedRecipient()
    {
        var connectorId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var people = new[] { PersonResult(1, "Ana Pérez", null, null) };
        var applications = new[]
        {
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 20, "GESTAR", "Gestar", new[] { connectorId })
        };

        var available = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(),
            Array.Empty<CertificationEvaluation>(),
            people,
            applications,
            new[] { Evidence(connectorId, available: true) });
        var unavailable = CertificationHierarchyProjection.BuildNodePage(
            runId,
            new CertificationHierarchyQuery(),
            Array.Empty<CertificationEvaluation>(),
            people,
            applications,
            new[] { Evidence(connectorId, available: false) });

        Assert.Equal(1, Assert.Single(available.Items).Statistics.Ok);
        Assert.Equal(1, Assert.Single(available.Items).Statistics.NoApplicableAccess);
        Assert.Equal(0, Assert.Single(available.Items).Statistics.CoverageIncomplete);
        Assert.Equal(1, Assert.Single(unavailable.Items).Statistics.Ok);
        Assert.Equal(1, Assert.Single(unavailable.Items).Statistics.NoApplicableAccess);
        Assert.Equal(0, Assert.Single(unavailable.Items).Statistics.CoverageIncomplete);
    }

    [Fact]
    public void MixedFindingAndCoverageErrorCountsOneAffectedPersonAndKeepsFindingInDetail()
    {
        var connectorId = Guid.NewGuid();
        var person = PersonResult(1, "Ana Pérez", null, null);
        var unaffected = PersonResult(2, "Bruno Díaz", null, null);
        var application = new CertificationHierarchyTechnicalApplication(10, "AD", "AD", 20, "APP", "Aplicación", [connectorId]);
        var evaluations = new[]
        {
            Evaluation("finding", 1, 100, "ana", 10, 20, "Aplicación", CertificationAccessComparisonResults.Missing),
            Evaluation("coverage", 1, 100, "ana", 10, 20, "Aplicación", CertificationAccessComparisonResults.NotEvaluable)
                with { AccessKind = CertificationAccessKinds.EvidenceCoverage, AccessCode = "EVIDENCE", AccessDisplayName = "Cobertura de evidencia", EvaluationExplanation = "Falló la captura del Conector AD.", EvidenceAvailable = false },
            Evaluation("other", 2, 200, "bruno", 10, 20, "Aplicación", CertificationAccessComparisonResults.Compliant)
        };
        var runId = Guid.NewGuid();
        var platform = Assert.Single(CertificationHierarchyProjection.BuildNodePage(runId,
            new CertificationHierarchyQuery(), evaluations, [person, unaffected], [application],
            [Evidence(connectorId, available: false)]).Items);

        Assert.Equal(2, platform.Statistics.People);
        Assert.Equal(1, platform.Statistics.CoverageIncomplete);
        Assert.Equal(1, platform.Statistics.Ok);
        Assert.Equal(1, platform.Statistics.Findings);
        Assert.Equal(0, platform.Statistics.NotEvaluableAccesses);

        var anaRoute = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(runId, "Ana", 1, 10,
            evaluations, [person, unaffected], [application], [Evidence(connectorId, available: false)]).Items);
        var detail = Assert.IsType<CertificationHierarchyPersonAccessDetail>(
            CertificationHierarchyProjection.BuildPersonAccessDetail(runId, anaRoute.RouteKey,
                person.Person.PersonPublicId, evaluations, [person, unaffected], [application],
                [Evidence(connectorId, available: false)]));
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, detail.Metrics.Status);
        Assert.Equal(1, detail.Metrics.FindingCount);
        Assert.Equal(CertificationAccessComparisonResults.Missing, Assert.Single(detail.Accesses).AccessComparisonResult);
        Assert.Equal("Falló la captura del Conector AD.", Assert.Single(detail.Incidents!).Message);
        Assert.Equal(1, detail.Metrics.TotalItems);
    }

    [Fact]
    public void FiveNotEvaluableAccessesCountOnePersonWithIncompleteCoverage()
    {
        var connectorId = Guid.NewGuid();
        var person = PersonResult(1, "Ignacio Sosa", null, null);
        var applications = new[] { new CertificationHierarchyTechnicalApplication(10, "SQL", "SQL", 20, "COMM", "Gestión Comercial", new[] { connectorId }) };
        var evaluations = Enumerable.Range(1, 5).Select(index => Evaluation($"sosa-{index}", 1, 100, "isosasql", 10, 20,
            "Gestión Comercial", CertificationAccessComparisonResults.NotEvaluable)).ToArray();

        var root = Assert.Single(CertificationHierarchyProjection.BuildNodePage(Guid.NewGuid(), new CertificationHierarchyQuery(),
            evaluations, [person], applications, [Evidence(connectorId, available: false)]).Items);

        Assert.Equal(1, root.Statistics.People);
        Assert.Equal(1, root.Statistics.CoverageIncomplete);
        Assert.Equal(100m, root.Statistics.CoverageIncompletePercentage);
        Assert.Equal(5, root.Statistics.NotEvaluableAccesses);
        Assert.Equal(0, root.Statistics.Findings);
    }

    [Fact]
    public void OneConnectorDiscoveryErrorAffectsBothApplicationsWithoutTwoItems()
    {
        var connectorId = Guid.NewGuid();
        var person = PersonResult(1, "Ana Fernández", null, null);
        var applications = new[]
        {
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 20, "INTRANET", "Intranet", [connectorId]),
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 21, "GESTAR", "Gestar", [connectorId])
        };
        var coverage = Evaluation("discovery", 1, 0, "", 10, 20, "Intranet",
            CertificationAccessComparisonResults.NotEvaluable) with
        {
            AccountId = null,
            BusinessApplicationId = null,
            AccessKind = CertificationAccessKinds.AccountDiscovery,
            AccessCode = $"DISCOVERY_{connectorId:N}",
            EvaluationExplanation = "Falló el descubrimiento del Conector."
        };
        var runId = Guid.NewGuid();
        var platform = Assert.Single(CertificationHierarchyProjection.BuildNodePage(runId,
            new CertificationHierarchyQuery(), [coverage], [person], applications, []).Items);
        Assert.Equal(1, platform.Statistics.CoverageIncomplete);
        Assert.Equal(0, platform.Statistics.NotEvaluableAccesses);
        var applicationPage = CertificationHierarchyProjection.BuildNodePage(runId,
            new CertificationHierarchyQuery(ParentKey: platform.Key), [coverage], [person], applications, []);
        Assert.Equal(2, applicationPage.Items.Count);
        Assert.All(applicationPage.Items, application => Assert.Equal(1, application.Statistics.CoverageIncomplete));
        Assert.All(applicationPage.Items, application => Assert.Equal(0, application.Statistics.NotEvaluableAccesses));
    }

    [Fact]
    public void DiscoveryCauseUsesTheExpectedAccessLineWhenItAlreadyExplainsTheError()
    {
        var connectorId = Guid.NewGuid();
        var person = PersonResult(1, "Ana Fernández", null, null);
        var applications = new[]
        {
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 20, "INTRANET", "Intranet", [connectorId]),
            new CertificationHierarchyTechnicalApplication(10, "AD", "Windows AD", 21, "GESTAR", "Gestar", [connectorId])
        };
        var discovery = Evaluation("discovery", 1, 0, "", 10, 20, "Intranet",
            CertificationAccessComparisonResults.NotEvaluable) with
        {
            AccountId = null, BusinessApplicationId = null,
            AccessKind = CertificationAccessKinds.AccountDiscovery,
            AccessCode = $"DISCOVERY_{connectorId:N}",
            EvaluationExplanation = "La política de nombres del Conector es inválida.",
            ConnectorName = "Windows AD Nova"
        };
        var expected = Evaluation("expected", 1, 100, "afernandez", 10, 20, "Intranet",
            CertificationAccessComparisonResults.NotEvaluable) with
        {
            Observed = false, EvidenceAvailable = false,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingSourceEvidence,
            RecipientResolution = new CertificationRecipientResolutionSnapshot(
                CertificationRecipientResolutionStatuses.Resolved, "", Guid.NewGuid(), "INTRANET", "Intranet",
                connectorId, "AD", "Windows AD", 1, Guid.NewGuid(), "afernandez", "Verified", "", "", "")
        };
        var evaluations = new[] { discovery, expected };
        var runId = Guid.NewGuid();
        var routes = CertificationHierarchyProjection.SearchPersonRoutes(runId, "Ana", 1, 10,
            evaluations, [person], applications, []).Items;
        var intranet = Assert.Single(routes, route => route.Path.Any(node => node.Name == "Intranet"));
        var gestar = Assert.Single(routes, route => route.Path.Any(node => node.Name == "Gestar"));
        var intranetDetail = Assert.IsType<CertificationHierarchyPersonAccessDetail>(
            CertificationHierarchyProjection.BuildPersonAccessDetail(runId, intranet.RouteKey,
                person.Person.PersonPublicId, evaluations, [person], applications, []));
        var gestarDetail = Assert.IsType<CertificationHierarchyPersonAccessDetail>(
            CertificationHierarchyProjection.BuildPersonAccessDetail(runId, gestar.RouteKey,
                person.Person.PersonPublicId, evaluations, [person], applications, []));

        var intranetAccess = Assert.Single(intranetDetail.Accesses);
        Assert.Equal(CertificationAccessKinds.TechnicalPermission, intranetAccess.AccessKind);
        Assert.Contains("La política de nombres del Conector es inválida.", intranetAccess.EvaluationExplanation);
        var intranetIncident = Assert.Single(intranetDetail.Incidents!);
        Assert.Equal(intranetIncident.Id, intranetAccess.IncidentId);
        Assert.Equal(1, intranetIncident.AffectedAccessCount);
        Assert.Empty(gestarDetail.Accesses);
        var gestarIncident = Assert.Single(gestarDetail.Incidents!);
        Assert.Equal("Windows AD Nova", gestarIncident.ConnectorName);
        Assert.Equal(intranetIncident.Id, gestarIncident.Id);
        Assert.Equal(0, gestarIncident.AffectedAccessCount);
    }

    [Fact]
    public void OrdersAllOrphanAccountsByVisibleColumnsBeforePagingAndKeepsScopeAndStableTies()
    {
        var runId = Guid.NewGuid();
        var names = new[] { "Zeta", "Alfa", "Alfa", "" };
        var applications = names.Select((name, i) => new CertificationHierarchyTechnicalApplication(10 + i, "P" + i, name, 20 + i, "A" + i, name, [])).ToArray();
        var evaluations = names.Select((name, i) => Evaluation("orden-" + i, null, 100 + i, name, 10 + i, 20 + i, name,
            i == 0 ? "Missing" : i == 1 ? "NotEvaluable" : "Compliant") with { TechnicalPlatformName = name }).ToList();
        evaluations.Add(Evaluation("fuera-alcance", null, 900, "Antes", 10, 99, "Antes", "Missing"));
        evaluations.Add(Evaluation("con-persona", 1, 901, "Antes", 10, 20, "Zeta", "Missing"));
        var baseline = CertificationHierarchyProjection.BuildOrphanAccountPage(runId, 1, 100, evaluations, applications);
        Assert.Equal(4, baseline.TotalCount);
        foreach (var field in new[] { "platform", "application", "account", "state" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = CertificationHierarchyProjection.BuildOrphanAccountPage(runId, 1, 2, evaluations, applications, field, direction);
            var second = CertificationHierarchyProjection.BuildOrphanAccountPage(runId, 2, 2, evaluations, applications, field, direction);
            var actual = first.Items.Concat(second.Items).ToArray();
            if (field == "state")
                Assert.Equal(direction == "asc" ? new[] { "deviation", "incomplete", "ok", "ok" } : new[] { "ok", "ok", "incomplete", "deviation" }, actual.Select(row => row.State));
            else
                Assert.Equal(direction == "asc" ? new[] { "Alfa", "Alfa", "Zeta", "Cuenta no identificada" }
                    : new[] { "Zeta", "Alfa", "Alfa", "Cuenta no identificada" }, actual.Select(row => row.AccountName));
            if (field != "state") Assert.Equal(baseline.Items.Where(x => x.AccountName == "Alfa").Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal),
                actual.Where(x => x.AccountName == "Alfa").Select(x => x.Key));
            Assert.Equal(4, first.TotalCount);
            Assert.Equal(4, actual.Select(x => x.Key).Distinct().Count());
        }
    }

    [Fact]
    public void ProvenAbsentAccountCountsOneErrorAndKeepsElevenMissingPermissionsInItsBranch()
    {
        var connectorId = Guid.NewGuid();
        var person = PersonResult(1, "Federico Sosa", null, null);
        var unaffected = PersonResult(2, "Paula Navarro", null, null);
        var applications = new[] { new CertificationHierarchyTechnicalApplication(10, "AD", "AD", 20, "APP", "Aplicación", [connectorId]) };
        var missing = Enumerable.Range(1, 11).Select(index => Evaluation($"missing-{index}", 1, 100, "fsosa", 10, 20,
            "Aplicación", CertificationAccessComparisonResults.Missing) with
        {
            EvaluationReasonCode = CertificationEvaluationReasonCodes.ExternalAccountAbsent,
            Observed = false, ConnectorName = "AD Nova"
        });
        var compliant = Enumerable.Range(1, 3).Select(index => Evaluation($"ok-{index}", 2, 200, "pnavarro", 10, 20,
            "Aplicación", CertificationAccessComparisonResults.Compliant));
        var evaluations = missing.Concat(compliant).ToArray();
        var runId = Guid.NewGuid();
        var root = Assert.Single(CertificationHierarchyProjection.BuildNodePage(runId, new CertificationHierarchyQuery(),
            evaluations, [person, unaffected], applications, []).Items);
        Assert.Equal(2, root.Statistics.People);
        Assert.Equal(1, root.Statistics.CoverageIncomplete);
        Assert.Equal(1, root.Statistics.Ok);
        Assert.Equal(0, root.Statistics.Deviation);
        Assert.Equal(11, root.Statistics.Findings);
        Assert.Equal(14, root.Statistics.Accesses);
        var route = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(runId, "Federico", 1, 10,
            evaluations, [person, unaffected], applications, []).Items);
        var detail = CertificationHierarchyProjection.BuildPersonAccessDetail(runId, route.RouteKey, person.Person.PersonPublicId,
            evaluations, [person, unaffected], applications, [])!;
        Assert.Equal(11, detail.Accesses.Count);
        Assert.Equal(11, detail.Metrics.FindingCount);
        Assert.Equal(11, Assert.Single(detail.Incidents!).AffectedAccessCount);
        Assert.All(detail.Accesses, access => Assert.Equal(detail.Incidents![0].Id, access.IncidentId));
    }

    [Theory]
    [InlineData("NotApplicable", 0, 0, 1)]
    [InlineData("Unrecognized", 1, 1, 0)]
    public void NeutralAndUnknownAccessesKeepHierarchyCoverageAndPersonStatusConsistent(
        string result, int accesses, int incomplete, int noApplicable)
    {
        var person = PersonResult(1, "Ana Pérez", null, null);
        var application = new CertificationHierarchyTechnicalApplication(10, "AD", "AD", 20, "APP", "Aplicación", []);
        var evaluation = Evaluation("access", 1, 100, "ana", 10, 20, "Aplicación", result);
        var runId = Guid.NewGuid();
        var root = Assert.Single(CertificationHierarchyProjection.BuildNodePage(runId, new(), [evaluation], [person], [application], []).Items);
        Assert.Equal(noApplicable, root.Statistics.Ok);
        Assert.Equal(accesses, root.Statistics.Accesses);
        Assert.Equal(0, root.Statistics.EvaluatedAccesses);
        Assert.Equal(0, root.Statistics.Findings);
        Assert.Equal(incomplete, root.Statistics.CoverageIncomplete);
        Assert.Equal(noApplicable, root.Statistics.NoApplicableAccess);
        var route = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(runId, "Ana", 1, 10,
            [evaluation], [person], [application], []).Items);
        var detail = Assert.IsType<CertificationHierarchyPersonAccessDetail>(CertificationHierarchyProjection.BuildPersonAccessDetail(
            runId, route.RouteKey, person.Person.PersonPublicId, [evaluation], [person], [application], []));
        Assert.Equal(noApplicable == 1 ? CertificationPersonResultStatuses.NoApplicableAccess
            : CertificationPersonResultStatuses.CoverageIncomplete, detail.Metrics.Status);
    }

    [Theory]
    [InlineData("Excess")]
    [InlineData("Missing")]
    [InlineData("Unmapped")]
    public void ConfirmedAccountFindingIsVisibleWithoutTechnicalAccessesOrEvaluationIncidents(string result)
    {
        var person = PersonResult(1, "Camila Rojas", null, null);
        var application = new CertificationHierarchyTechnicalApplication(10, "SQL", "SQL Server", 20, "GC", "Gestión Comercial", []);
        var account = Evaluation("cuenta-extra", 1, 100, "crojas_extra", 10, 20, "Gestión Comercial", result, Guid.NewGuid()) with
        {
            AccessKind = CertificationAccessKinds.PlatformAccount, AccessDisplayName = "crojas_extra",
            Expected = result == "Missing", Observed = result != "Missing"
        };
        var finding = Finding(account);
        var runId = Guid.NewGuid();
        var route = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(runId, "Camila", 1, 10,
            [account], [person], [application], []).Items);
        var detail = CertificationHierarchyProjection.BuildPersonAccessDetail(runId, route.RouteKey,
            person.Person.PersonPublicId, [account], [person], [application], [], [finding])!;
        Assert.Equal("deviation", route.State);
        Assert.Equal(CertificationPersonResultStatuses.WithFindings, detail.Metrics.Status);
        Assert.Equal(1, detail.Metrics.AccountFindingCount);
        Assert.Equal(0, detail.Metrics.EvaluatedCount);
        Assert.Empty(detail.Accesses);
        Assert.Empty(detail.Incidents!);
        Assert.Equal(finding.Id, Assert.Single(detail.AccessDeviations).Id);
        Assert.Equal(account.CertificationItemId, Assert.Single(detail.Evaluations).CertificationItemId);
    }

    [Fact]
    public void BranchFindingsKeepAccessesAndAccountsAndExcludeOtherPeopleApplicationsAndInconclusiveItems()
    {
        var person = PersonResult(1, "Camila Rojas", null, null);
        var other = PersonResult(2, "Otra Persona", null, null);
        var applications = new[] {
            new CertificationHierarchyTechnicalApplication(10, "SQL", "SQL Server", 20, "GC", "Gestión Comercial", []),
            new CertificationHierarchyTechnicalApplication(10, "SQL", "SQL Server", 21, "OTRA", "Otra Aplicación", [])
        };
        var account = Evaluation("cuenta", 1, 100, "crojas_extra", 10, 20, "Gestión Comercial", "Excess", Guid.NewGuid())
            with { AccessKind = CertificationAccessKinds.PlatformAccount };
        var access = Evaluation("permiso", 1, 100, "crojas", 10, 20, "Gestión Comercial", "Missing", Guid.NewGuid());
        var inconclusive = Evaluation("sin-evidencia", 1, 100, "crojas", 10, 20, "Gestión Comercial", "NotEvaluable", Guid.NewGuid())
            with { EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingSourceEvidence, EvidenceAvailable = false };
        var otherApp = account with { CanonicalKey = "otra-app", BusinessApplicationId = 21, CertificationItemId = Guid.NewGuid() };
        var otherPerson = account with { CanonicalKey = "otra-persona", PersonId = 2, CertificationItemId = Guid.NewGuid() };
        var evaluations = new[] { account, access, inconclusive, otherApp, otherPerson };
        var findings = evaluations.Select(Finding).ToArray();
        var runId = Guid.NewGuid();
        var route = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(runId, "Camila", 1, 10,
            evaluations, [person, other], applications, []).Items.Where(row => row.Path.Any(node => node.Name == "Gestión Comercial")));
        var detail = CertificationHierarchyProjection.BuildPersonAccessDetail(runId, route.RouteKey,
            person.Person.PersonPublicId, evaluations, [person, other], applications, [], findings)!;
        Assert.Equal(2, detail.Accesses.Count);
        Assert.Equal(3, detail.Evaluations.Count);
        Assert.Equal(1, detail.Metrics.FindingCount);
        Assert.Equal(1, detail.Metrics.AccountFindingCount);
        Assert.Equal(new[] { account.CertificationItemId, access.CertificationItemId }.OrderBy(id => id),
            detail.AccessDeviations.Select(row => (Guid?)row.ItemId).OrderBy(id => id));
        Assert.Single(detail.Incidents!);
    }

    private static CertificationAccessDeviationView Finding(CertificationEvaluation evaluation) => new(
        Id: Guid.NewGuid(), ItemId: evaluation.CertificationItemId!.Value,
        DeviationNumber: "D-1", Type: "UnexpectedAccount", Status: "Open", Severity: "Medium",
        Description: evaluation.EvaluationExplanation, Recommendation: "Investigate",
        PersonId: evaluation.PersonId, AccountId: evaluation.AccountId,
        TechnicalPlatformId: evaluation.TechnicalPlatformId, BusinessApplicationId: evaluation.BusinessApplicationId,
        TechnicalPermissionId: null, PersonDisplayName: evaluation.PersonName,
        EmployeeNumber: evaluation.EmployeeNumber, AccountName: evaluation.AccountName,
        TechnicalPlatformName: evaluation.TechnicalPlatformName, ApplicationName: evaluation.ApplicationName,
        PermissionName: "", FindingType: evaluation.AccessComparisonResult, Justification: "");

    private static CertificationPersonResult PersonResult(
        long personId,
        string name,
        CertificationFormalAssignmentContext? formalAssignment,
        CertificationLaborRoleContext? laborRole
    )
    {
        var person = new CertificationPersonContextSnapshot(
            personId,
            Guid.NewGuid(),
            1,
            name,
            $"LEG-{personId}",
            DateTimeOffset.Parse("2026-08-18T12:00:00Z"),
            formalAssignment is null ? Array.Empty<CertificationFormalAssignmentContext>() : new[] { formalAssignment },
            laborRole is null ? Array.Empty<CertificationLaborRoleContext>() : new[] { laborRole },
            Array.Empty<CertificationAgileRoleContext>());
        return new CertificationPersonResult(
            person,
            CertificationPersonResultSemantics.Consolidate(Array.Empty<string>()),
            true);
    }

    private static CertificationEvaluation Evaluation(
        string key,
        long? personId,
        long accountId,
        string accountName,
        long platformId,
        long applicationId,
        string applicationName,
        string result,
        Guid? certificationItemId = null
    )
    {
        return new(
            key,
            personId,
            accountId,
            platformId,
            applicationId,
            CertificationAccessKinds.TechnicalPermission,
            5001,
            "PERMISO",
            "Permiso",
            result,
            true,
            true,
            "Medium",
            string.Empty,
            string.Empty,
            Array.Empty<CertificationAccessSource>(),
            Array.Empty<CertificationObservedSource>(),
            true,
            personId.HasValue ? $"Persona {personId}" : string.Empty,
            personId.HasValue ? $"LEG-{personId}" : string.Empty,
            accountName,
            "Windows AD",
            applicationName,
            string.Empty,
            certificationItemId);
    }

    private static CertificationEvidenceSourceView Evidence(
        Guid connectorId,
        bool available
    )
    {
        return new(
            connectorId,
            "AD",
            "Windows AD",
            "ActiveDirectory",
            available ? "Succeeded" : "Failed",
            null,
            available,
            false,
            1,
            1,
            available ? 0 : 1,
            0,
            DateTimeOffset.Parse("2026-08-18T12:00:00Z"),
            available ? "Evidencia disponible." : "La fuente no respondió.");
    }
}
