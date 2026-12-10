using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class NotificationContent194Tests
{
    [Fact]
    public void FirstPublicContextSnapshot194KeepsItsEvidenceAndDoesNotExposeTheInternalResourceType()
    {
        const string evidence = """
            {"Version":1,"Context":{"Operation":"Modificar atributos","Resource":"Política histórica","RequestedBy":"admin",
            "RequestReason":"","Observations":"","Changes":[{"Field":"Nombre","Before":"Anterior","After":"Aplicado"}],
            "ResourceType":"AccessGovernancePolicy"}}
            """;
        var context = NotificationCatalogContext.Read(evidence)!;
        Assert.True(context.IsPublicEventSnapshot); Assert.Empty(context.ResourceType);
        Assert.Equal("Política histórica", context.Resource); Assert.Equal("Anterior", Assert.Single(context.Changes).Before);
        Assert.Contains("AccessGovernancePolicy", evidence);
    }

    [Fact]
    public void EvaluationCountsDescribeItemsIncludingAccountFindings()
    {
        var summary = NotificationResultCounts.Evaluation(new CertificationCampaignRun { EvaluatedCount = 3,
            CompliantCount = 2, NotEvaluableCount = 1, AvailableEvidenceSourceCount = 4, UnavailableEvidenceSourceCount = 2 });
        Assert.Contains("Ítems evaluados: 3", summary); Assert.DoesNotContain("Accesos evaluados", summary);
        Assert.Contains("conformes: 2", summary); Assert.Contains("no evaluables: 1", summary);
    }

    [Theory]
    [InlineData("verified:1", "ProcessResult", "Fecha de verificación humana")]
    [InlineData("annotation:1", "ProcessResult", "Fecha de registro")]
    [InlineData("started", "ProcessStarted", "Inicio")]
    [InlineData("result", "ProcessResult", "Finalización")]
    public void RegisteredFactDateUsesItsProducerSemantics(string phase, string kind, string expected)
    {
        var id = Guid.NewGuid();
        var notice = new NotificationOccurrence { SourceType = RegisteredRunNotice.Source, SourceId = id, ResourceId = Guid.NewGuid(),
            ResourceType = nameof(CertificationCampaignRun), EventKey = $"registered-run:{id:D}:{phase}", Kind = kind,
            Title = "Título sin semántica de fecha" };
        Assert.Equal(expected, NotificationEventDateLabel.For(notice));
    }

    [Fact]
    public void ResultCountsDistinguishAccountsTasksAndUnverifiedAdministrativeClosures()
    {
        var tasks = new[] {
            new AccessRemediationTask { Id = 1, AccountId = 10, Status = AccessRemediationStatuses.Verified, IsDryRunOnly = false },
            new AccessRemediationTask { Id = 2, AccountId = 10, Status = AccessRemediationStatuses.Failed },
            new AccessRemediationTask { Id = 3, AccountId = 20, Status = AccessRemediationStatuses.Cancelled },
            new AccessRemediationTask { Id = 4, AccountId = 20, Status = AccessRemediationStatuses.Rejected },
            new AccessRemediationTask { Id = 5, AccountId = 20, Status = AccessRemediationStatuses.Closed },
            new AccessRemediationTask { Id = 6, AccountId = 20, Status = AccessRemediationStatuses.Verified, IsDryRunOnly = true }
        };
        var summary = NotificationResultCounts.Access(tasks.Concat([tasks[0]]));
        Assert.Contains("Cuentas del alcance: 2", summary); Assert.Contains("Tareas de acceso: 6", summary);
        Assert.Contains("verificadas: 1", summary); Assert.Contains("con errores: 1", summary);
        Assert.Contains("advertencias o cierre administrativo: 2", summary);
        Assert.Contains("rechazadas: 1", summary); Assert.Contains("canceladas: 1", summary); Assert.Contains("pendientes: 0", summary);
    }

    [Fact]
    public void ResultCountsSeparateIdentityChecksCreationsRetirementChecksAndAccessChanges()
    {
        var tasks = new[] {
            new AccessRemediationTask { Id = 1, AccountId = 10, RemediationType = "GovernedAccountResolveOrLink", Status = AccessRemediationStatuses.Failed },
            new AccessRemediationTask { Id = 2, AccountId = 10, RemediationType = AccessRemediationTypes.RecipientClosureVerification, Status = AccessRemediationStatuses.Verified, IsDryRunOnly = false },
            new AccessRemediationTask { Id = 3, AccountId = 20, RemediationType = "GovernedPermissionGrant", TechnicalPermissionId = 30, Status = AccessRemediationStatuses.Verified, IsDryRunOnly = false },
            new AccessRemediationTask { Id = 4, AccountId = 20, RemediationType = "GovernedAccountCreate", Status = AccessRemediationStatuses.Failed }
        };
        var summary = NotificationResultCounts.Access(tasks.Concat([tasks[0]]));
        Assert.Contains("Cuentas del alcance: 2.", summary);
        Assert.Contains("Comprobaciones de identidad externa: 1; verificadas: 0; con errores: 1", summary);
        Assert.Contains("Creaciones de identidad externa: 1; verificadas: 0; con errores: 1", summary);
        Assert.Contains("Comprobaciones para retirar vínculos: 1; verificadas: 1; con errores: 0", summary);
        Assert.Contains("Tareas de acceso: 1; verificadas: 1; con errores: 0", summary);
    }

    [Theory]
    [InlineData(true, "{\"reconciliation\":{\"Outcome\":\"NoAffectedTargets\"}}")]
    [InlineData(true, "{}", "{\"reconciliation\":{\"Outcome\":\"NoAffectedTargets\"}}")]
    [InlineData(false, "{}")]
    [InlineData(false, "{\"reconciliation\":null}")]
    [InlineData(false, "{\"reconciliation\":{\"Outcome\":\"Failed\"}}")]
    [InlineData(false, "{\"reconciliation\":{\"Outcome\":\"NoAffectedTargets\"}}", "{\"reconciliation\":{\"Outcome\":\"Applied\"}}")]
    [InlineData(false, "{\"reconciliation\":{\"Outcome\":\"NoAffectedTargets\"}}", "no es JSON")]
    public void EmptyAccessScopeRequiresAnExplicitConsistentReconciliationResult(bool expected, params string[] results)
        => Assert.Equal(expected, OrganizationalNoticeService.AllReconciliationsHaveNoAffectedTargets(results));
}
