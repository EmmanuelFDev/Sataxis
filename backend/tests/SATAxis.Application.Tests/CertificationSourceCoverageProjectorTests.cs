using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationSourceCoverageProjectorTests
{
    [Fact]
    public void PartialSourceAffectsOnlyTheAccountWithoutProofOfAbsence()
    {
        var connectorId = Guid.NewGuid();
        var source = Source(connectorId, "CompletedWithWarnings", [100]);
        var recipients = new[]
        {
            Recipient(1, 100, connectorId),
            Recipient(2, 200, connectorId)
        };

        var error = Assert.Single(CertificationSourceCoverageProjector.Project(recipients, [source], []));

        Assert.Equal(2, error.PersonId);
        Assert.Equal(200, error.AccountId);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, error.AccessComparisonResult);
        Assert.Equal("Conector de prueba", error.ConnectorName);
        Assert.Contains("Cuenta 200", error.EvaluationExplanation);
    }

    [Fact]
    public void FailedSourceDoesNotContaminateAnotherConnector()
    {
        var failedConnector = Guid.NewGuid();
        var completeConnector = Guid.NewGuid();
        var recipients = new[]
        {
            Recipient(1, 100, failedConnector),
            Recipient(2, 200, completeConnector)
        };
        var failed = Source(failedConnector, "Failed", [] ) with
        {
            RunId = null,
            ErrorCount = 1,
            Message = "El Conector no respondió."
        };
        var complete = Source(completeConnector, "Completed", [200]);

        var error = Assert.Single(CertificationSourceCoverageProjector.Project(recipients, [failed, complete], []));

        Assert.Equal(1, error.PersonId);
        Assert.Contains("El Conector no respondió.", error.EvaluationExplanation);
    }

    [Fact]
    public void SourceWithNoTargetsDoesNotCreateAnError()
    {
        var connectorId = Guid.NewGuid();
        var source = Source(connectorId, CertificationEvidenceSourceEvaluator.NoTargets, []) with
        {
            RunId = null,
            TargetAccountCount = 0
        };

        Assert.Empty(CertificationSourceCoverageProjector.Project([Recipient(1, 100, connectorId)], [source], []));
    }

    [Fact]
    public void ExpectedAccessWithoutEvidenceCarriesTheErrorWithoutASecondCoverageLine()
    {
        var connectorId = Guid.NewGuid();
        var recipient = Recipient(1, 100, connectorId);
        var expectedAccess = Access(recipient) with
        {
            AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingSourceEvidence,
            RecipientResolution = Resolution(connectorId),
            Expected = true
        };

        Assert.Empty(CertificationSourceCoverageProjector.Project(
            [recipient], [Source(connectorId, "Failed", [])], [expectedAccess]));
    }

    [Fact]
    public void MissingEvidenceOnAnotherConnectorDoesNotHideThisConnectorError()
    {
        var connectorId = Guid.NewGuid();
        var recipient = Recipient(1, 100, connectorId);
        var otherConnectorAccess = Access(recipient) with
        {
            AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingSourceEvidence,
            RecipientResolution = Resolution(Guid.NewGuid()),
            Expected = true
        };

        Assert.Single(CertificationSourceCoverageProjector.Project(
            [recipient], [Source(connectorId, "Failed", [])], [otherConnectorAccess]));
    }

    [Fact]
    public void ObservedExcessRemainsVisibleAndIncompleteSourceStillHasCoverageError()
    {
        var connectorId = Guid.NewGuid();
        var recipient = Recipient(1, 100, connectorId);
        var observedExcess = Access(recipient) with
        {
            AccessComparisonResult = CertificationAccessComparisonResults.Excess,
            Observed = true
        };

        var error = Assert.Single(CertificationSourceCoverageProjector.Project(
            [recipient], [Source(connectorId, "Failed", [])], [observedExcess]));
        Assert.Equal(CertificationAccessKinds.EvidenceCoverage, error.AccessKind);
    }

    [Fact]
    public void MissingCaptureKeepsTheKnownConnectorName()
    {
        var recipient = Recipient(1, 100, Guid.NewGuid()) with { ConnectorName = "SQL Server · Gestión Comercial" };

        var error = Assert.Single(CertificationSourceCoverageProjector.Project([recipient], [], []));

        Assert.Equal("SQL Server · Gestión Comercial", error.ConnectorName);
        Assert.Contains("SQL Server · Gestión Comercial", error.EvaluationExplanation);
    }

    private static CertificationEvaluation Access(CertificationSourceCoverageRecipient recipient) =>
        new("access", recipient.PersonId, recipient.AccountId, recipient.TechnicalPlatformId,
            recipient.BusinessApplicationId, CertificationAccessKinds.TechnicalPermission, 1,
            "ACCESS", "Acceso", CertificationAccessComparisonResults.Compliant, false, false,
            "Medium", "", "", [], []);

    private static CertificationRecipientResolutionSnapshot Resolution(Guid connectorId) =>
        new(CertificationRecipientResolutionStatuses.Resolved, "", Guid.NewGuid(), "APP", "Aplicación",
            connectorId, "CONN", "Conector", 1, Guid.NewGuid(), "Cuenta", "Verified", "", "", "");

    private static CertificationSourceCoverageRecipient Recipient(long personId, long accountId, Guid connectorId) =>
        new(personId, accountId, 20, 10, connectorId, $"Cuenta {accountId}", "Aplicación", "Plataforma", "Conector de catálogo");

    private static CertificationEvidenceSourceResult Source(Guid connectorId, string status, IReadOnlyList<long> absent) =>
        new(connectorId, "CONN", "Conector de prueba", "SqlServer", status, Guid.NewGuid(),
            1, 1, 0, 0, DateTimeOffset.Parse("2026-09-30T12:00:00Z"), "Captura de prueba.",
            AbsenceEvidenceComplete: false, TargetAccountCount: 2, AbsenceAccountIds: absent);
}
