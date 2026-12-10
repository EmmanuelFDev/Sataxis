using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationEvaluationEvidenceProjectionTests
{
    [Fact]
    public void PersistsAndProjectsRecipientCoverageReason()
    {
        var resolution = new CertificationRecipientResolutionSnapshot(
            CertificationRecipientResolutionStatuses.Missing,
            CertificationEvaluationReasonCodes.MissingRecipientAccount,
            Guid.NewGuid(),
            "APP",
            "Aplicación",
            Guid.NewGuid(),
            "CON",
            "Conector",
            0,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            Guid.NewGuid());
        var evaluation = new CertificationEvaluation(
            "1|no-account|2|3|TechnicalPermission|4",
            1,
            null,
            3,
            2,
            CertificationAccessKinds.TechnicalPermission,
            4,
            "PERM",
            "Permiso",
            CertificationAccessComparisonResults.NotEvaluable,
            true,
            false,
            "Medium",
            "ResolveRecipientAccount",
            "No existe una Cuenta receptora exacta.",
            [new CertificationAccessSource("DirectAssignment", 1, "Asignación", "Asignación", "Requerido", CertificationExpectedStates.Required)],
            Array.Empty<CertificationObservedSource>(),
            true,
            EvaluationReasonCode: CertificationEvaluationReasonCodes.MissingRecipientAccount,
            RecipientResolution: resolution);
        var item = Assert.Single(CertificationItemBuilder.Build(
            10,
            new CertificationCampaignRun
            {
                Id = 20,
                PublicId = Guid.NewGuid(),
                EvaluationVersion = CertificationEvaluationVersions.Current
            },
            [evaluation],
            DateTimeOffset.UtcNow));

        var projected = CertificationEvaluationProjector.Project(item);

        Assert.Equal(CertificationEvaluationReasonCodes.MissingRecipientAccount, projected.EvaluationReasonCode);
        Assert.Equal(resolution.ConnectorId, projected.RecipientResolution?.ConnectorId);
        Assert.Equal(resolution.RelatedDeviationId, projected.RecipientResolution?.RelatedDeviationId);
        Assert.True(projected.EvidenceAvailable);
    }

    [Fact]
    public void HistoricalNotEvaluableItemWithoutStructuredReasonRemainsWithoutEvidence()
    {
        var projected = CertificationEvaluationProjector.Project(new CertificationItem
        {
            CanonicalAccessKey = "legacy",
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            AccessCode = "LEGACY",
            AccessDisplayName = "Legado",
            AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable,
            AccessEvaluationEvidenceJson = "{}"
        });

        Assert.False(projected.EvidenceAvailable);
        Assert.Equal(string.Empty, projected.EvaluationReasonCode);
    }

    [Fact]
    public void PersistsDiscoveryConnectorNameWithoutRecipientResolution()
    {
        var evaluation = new CertificationEvaluation(
            "AccountDiscovery|person|connector", 1, null, 3, null,
            CertificationAccessKinds.AccountDiscovery, null, "DISCOVERY_123456781234123412341234567890ab",
            "Cobertura de descubrimiento de Cuentas",
            CertificationAccessComparisonResults.NotEvaluable, false, false, "Medium", "ReviewAccountDiscovery",
            "No se encontró la Cuenta externa.", [], [], false,
            EvaluationReasonCode: "AccountDiscoveryMissingExternalAccount",
            ConnectorName: "SAT Control Stage");
        var item = Assert.Single(CertificationItemBuilder.Build(10,
            new CertificationCampaignRun { Id = 20, PublicId = Guid.NewGuid(), EvaluationVersion = CertificationEvaluationVersions.Current },
            [evaluation], DateTimeOffset.UtcNow));

        var projected = CertificationEvaluationProjector.Project(item);

        Assert.Equal("SAT Control Stage", projected.ConnectorName);
        Assert.Null(projected.RecipientResolution);
    }

    [Theory]
    [InlineData(CertificationAccessKinds.AccountDiscovery, "DISCOVERY_")]
    [InlineData(CertificationAccessKinds.EvidenceCoverage, "EVIDENCE_")]
    public void ReadsCoverageConnectorIdFromHistoricalItem(string accessKind, string prefix)
    {
        var connectorId = Guid.NewGuid();
        var item = new CertificationItem { AccessKind = accessKind, AccessCode = $"{prefix}{connectorId:N}" };

        Assert.Equal(connectorId, CertificationCampaignApplicationService.CoverageConnectorId(item));
    }
}
