using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationEvidenceSourceEvaluatorTests
{
    [Fact]
    public void PhysicalAbsenceRequiresTheSameCapturedPersonAccountConnectorIdentityAndRepository()
    {
        var connector = Guid.NewGuid();
        var proof = new CertificationExternalAccountAbsence(12, 1, "ana", "stable-ana", "SID", "dominio",
            DateTimeOffset.UtcNow, "{\"matchCount\":0}");
        var source = CreateSource(ConnectorRunStatuses.CompletedWithWarnings, Guid.NewGuid(), 0) with
        {
            ConnectorId = connector, RecordsRead = 0, WarningCount = 1, AbsenceEvidenceComplete = false,
            AbsenceAccountIds = [], ConfirmedAbsentAccounts = [proof]
        };
        var recipient = new CertificationRecipientResolutionSnapshot(CertificationRecipientResolutionStatuses.Resolved,
            "", Guid.NewGuid(), "APP", "Aplicación", connector, "AD", "Conector", 1, Guid.NewGuid(), "ana", "Verified",
            proof.ExternalAccountId, proof.ExternalAccountIdType, proof.ExternalScope);
        var fact = new CertificationAccessFact(1, 12, null, null, null, 10, 20,
            CertificationAccessKinds.TechnicalPermission, 100, "PERM", "Permiso", "Medium", false, [], [],
            RecipientResolution: recipient);
        Assert.True(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source, fact));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 12));
        Assert.False(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source with { RunId = null }, fact));
        Assert.False(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source with { ErrorCount = 1 }, fact));
        Assert.False(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source with { ConnectorId = Guid.NewGuid() }, fact));
        foreach (var other in new[]
        {
            proof with { PersonId = 2 }, proof with { AccountId = 13 }, proof with { ExternalAccountId = "replacement" },
            proof with { ExternalAccountIdType = "SqlTableKey" }, proof with { ExternalScope = "otro-dominio" }, proof with { EvidenceJson = "" }
        })
            Assert.False(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source with { ConfirmedAbsentAccounts = [other] }, fact));
        Assert.False(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source, fact with
        {
            RecipientResolution = recipient with { Status = CertificationRecipientResolutionStatuses.Ambiguous }
        }));
    }

    [Theory]
    [InlineData(ConnectorRunStatuses.Completed)]
    [InlineData(ConnectorRunStatuses.CompletedWithWarnings)]
    public void EmptyIncompleteCaptureIsUnavailableWithoutInventingTechnicalFailure(string status)
    {
        var source = CreateSource(status, Guid.NewGuid(), 0) with
        {
            RecordsRead = 0, RecordsNormalized = 0, WarningCount = 2,
            AbsenceEvidenceComplete = false, AbsenceAccountIds = [], TargetAccountCount = 48
        };

        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(source));
        Assert.True(CertificationEvidenceSourceEvaluator.RequiresRetry(source));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 12));
        var view = Assert.Single(CertificationEvidenceSourceViewProjector.Project(
            [source], new Dictionary<Guid, CertificationEvidenceCaptureCounts>()));
        Assert.Equal(status, view.Status);
        Assert.Equal(0, view.ErrorCount);
        Assert.False(view.EvidenceAvailable);
    }

    [Fact]
    public void EmptyCaptureWithExplicitCompleteCoverageRemainsAvailable()
    {
        var source = CreateSource(ConnectorRunStatuses.Completed, Guid.NewGuid(), 0) with
        {
            RecordsRead = 0, RecordsNormalized = 0, AbsenceEvidenceComplete = true,
            AbsenceAccountIds = [12], TargetAccountCount = 1
        };
        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(source));
        Assert.False(CertificationEvidenceSourceEvaluator.RequiresRetry(source));
        Assert.True(CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 12));
    }

    [Theory]
    [InlineData(ConnectorRunStatuses.Completed)]
    [InlineData(ConnectorRunStatuses.CompletedWithWarnings)]
    [InlineData("Success")]
    public void EvidenceIsAvailableForSuccessfulRunWithoutErrors(
        string status
    )
    {
        var source = CreateSource(
            status,
            Guid.NewGuid(),
            0);

        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(source));
    }

    [Fact]
    public void EvidenceIsUnavailableWithoutRun()
    {
        var source = CreateSource(
            ConnectorRunStatuses.Completed,
            null,
            0);

        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(source));
    }

    [Fact]
    public void EvidenceIsUnavailableWhenRunHasErrors()
    {
        var source = CreateSource(
            ConnectorRunStatuses.CompletedWithWarnings,
            Guid.NewGuid(),
            1);

        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(source));
    }

    [Fact]
    public void EvidenceIsUnavailableForNonSuccessfulStatus()
    {
        var source = CreateSource(
            ConnectorRunStatuses.Failed,
            Guid.NewGuid(),
            0);

        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(source));
    }

    [Fact]
    public void ConnectorWithoutTargetsIsNotEvidenceOrRetryableFailureAndProjectsTargetCount()
    {
        var noTargets = CreateSource(CertificationEvidenceSourceEvaluator.NoTargets, null, 0) with
        {
            RecordsRead = 0,
            RecordsNormalized = 0,
            TargetAccountCount = 0
        };
        var captured = CreateSource(ConnectorRunStatuses.Completed, Guid.NewGuid(), 0) with
        {
            TargetAccountCount = 1
        };

        Assert.True(CertificationEvidenceSourceEvaluator.IsNotApplicable(noTargets));
        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(noTargets));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(noTargets));
        Assert.False(CertificationEvidenceSourceEvaluator.RequiresRetry(noTargets));
        Assert.False(CertificationEvidenceSourceEvaluator.IsNotApplicable(captured));
        Assert.False(CertificationEvidenceSourceEvaluator.RequiresRetry(captured));

        var views = CertificationEvidenceSourceViewProjector.Project(
            new[] { noTargets, captured },
            new Dictionary<Guid, CertificationEvidenceCaptureCounts>());
        Assert.Equal(new int?[] { 0, 1 }, views.Select(view => view.TargetAccountCount));
    }

    [Fact]
    public void CompletedCaptureProvesAbsenceButWarningsDoNot()
    {
        var completed = CreateSource(ConnectorRunStatuses.Completed, Guid.NewGuid(), 0);
        var partial = CreateSource(ConnectorRunStatuses.CompletedWithWarnings, Guid.NewGuid(), 0)
            with { WarningCount = 2, RecordsNormalized = 0 };

        Assert.True(CertificationEvidenceSourceEvaluator.ProvesAbsence(completed));
        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(partial));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(partial));
    }

    [Fact]
    public void OnlyUnmappedExternalAccessWithCompleteCaptureProvesAbsence()
    {
        var codes = new[] { ConnectorCaptureWarningCodes.UnmappedAccess };
        Assert.True(CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 1, codes));
        var source = CreateSource(ConnectorRunStatuses.CompletedWithWarnings, Guid.NewGuid(), 0)
            with { WarningCount = 1, AbsenceEvidenceComplete = true };
        Assert.True(CertificationEvidenceSourceEvaluator.ProvesAbsence(source));
    }

    [Fact]
    public void PartialCaptureProvesAbsenceOnlyForItsCompleteAccounts()
    {
        var source = CreateSource(ConnectorRunStatuses.CompletedWithWarnings, Guid.NewGuid(), 0)
            with
            {
                WarningCount = 3,
                AbsenceEvidenceComplete = false,
                TargetAccountCount = 53,
                AbsenceAccountIds = [12]
            };

        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source));
        Assert.True(CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 12));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 13));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(
            source with { Status = ConnectorRunStatuses.Failed }, 12));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(
            source with { AbsenceAccountIds = null, AbsenceEvidenceComplete = true }, 12));
    }

    [Fact]
    public void PartialAdCaptureCanEvaluateFourMissingGroupsWithoutClearingOtherAccounts()
    {
        var warningCodes = new[]
        {
            ConnectorCaptureWarningCodes.UnmappedAccess,
            ConnectorCaptureWarningCodes.UnresolvedAccount,
            ConnectorCaptureWarningCodes.IncompleteCoverage
        };
        Assert.True(CertificationEvidenceSourceEvaluator.CaptureMayProveAccountAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 3, warningCodes));
        var source = CreateSource(ConnectorRunStatuses.CompletedWithWarnings, Guid.NewGuid(), 0)
            with { WarningCount = 3, AbsenceEvidenceComplete = false, AbsenceAccountIds = [12] };
        var expectedCodes = new[]
        {
            "TRNL_PTCAJE", "TRNN_PTCAJE", "GrupoGenerico1", "GrupoGenerico2"
        };
        var facts = expectedCodes.Select((code, index) => new CertificationAccessFact(
                7, 12, null, null, null, 1, 570, CertificationAccessKinds.TechnicalPermission,
                index + 1, code, code, "Medium", false,
                [new CertificationAccessSource("FormalPositionRole", 1, "Cajero", "Cajero", "Rol vigente")],
                [], EvidenceAvailable: CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 12)))
            .Append(new CertificationAccessFact(
                8, 13, null, null, null, 1, 570, CertificationAccessKinds.TechnicalPermission,
                1, expectedCodes[0], expectedCodes[0], "Medium", false,
                [new CertificationAccessSource("FormalPositionRole", 1, "Cajero", "Cajero", "Rol vigente")],
                [], EvidenceAvailable: CertificationEvidenceSourceEvaluator.ProvesAbsence(source, 13)))
            .ToArray();
        var evaluations = new CertificationEvaluationEngine().Evaluate(facts, CertificationScope.All);
        Assert.Equal(4, evaluations.Count(x => x.AccountId == 12
            && x.AccessComparisonResult == CertificationAccessComparisonResults.Missing));
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable,
            Assert.Single(evaluations, x => x.AccountId == 13).AccessComparisonResult);
    }

    [Theory]
    [InlineData(ConnectorCaptureWarningCodes.AmbiguousAccess, true)]
    [InlineData(ConnectorCaptureWarningCodes.UnresolvedAccount, true)]
    [InlineData(ConnectorCaptureWarningCodes.IdentityResolutionError, true)]
    [InlineData(ConnectorCaptureWarningCodes.IncompleteCoverage, true)]
    [InlineData(ConnectorCaptureWarningCodes.SapRoleCompositionInconsistent, true)]
    [InlineData(ConnectorCaptureWarningCodes.SapUnrelatedMasterDataWarning, true)]
    [InlineData("CAPTURE_WARNING", false)]
    public void AccountEvidenceAcceptsOnlyKnownWarningsWithPerAccountCoverage(string warning, bool allowed)
    {
        Assert.Equal(allowed, CertificationEvidenceSourceEvaluator.CaptureMayProveAccountAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 1, [warning]));
        Assert.False(CertificationEvidenceSourceEvaluator.CaptureMayProveAccountAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 2, [warning]));
        Assert.False(CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 1, [warning]));
    }

    [Fact]
    public void AmbiguousUncapturedOutOfScopeAndTruncatedAccountsCannotProveAbsence()
    {
        var captured = new HashSet<long> { 12, 13, 14 };
        var incomplete = new HashSet<long> { 13 };
        var targets = new HashSet<long> { 12, 13, 15 };

        Assert.Equal([12], ConnectorCaptureService.CompleteCapturedAccountIds(
            captured, incomplete, 3, 50_000, targets));
        Assert.Empty(ConnectorCaptureService.CompleteCapturedAccountIds(
            captured, incomplete, 50_000, 50_000, targets));
        Assert.Empty(ConnectorCaptureService.CompleteCapturedAccountIds(
            new HashSet<long>(), incomplete, 0, 50_000, targets));
    }

    [Fact]
    public void UncatalogedGroupDoesNotChangeTwoCatalogedMissingAccesses()
    {
        var source = CreateSource(ConnectorRunStatuses.CompletedWithWarnings, Guid.NewGuid(), 0)
            with { WarningCount = 1, AbsenceEvidenceComplete = true };
        var evidenceAvailable = CertificationEvidenceSourceEvaluator.ProvesAbsence(source);
        var expected = new[] { "TRNL_PTCAJE", "TRNN_PTCAJE" }
            .Select((code, index) => new CertificationAccessFact(
                12, 12, null, null, null, 1, 570,
                CertificationAccessKinds.TechnicalPermission, index + 1, code, code,
                "Medium", false,
                new[] { new CertificationAccessSource("FormalPositionRole", 1, "Cajero", "Cajero", "Rol vigente", CertificationExpectedStates.Required) },
                Array.Empty<CertificationObservedSource>(),
                EvidenceAvailable: evidenceAvailable))
            .ToArray();

        var items = new CertificationEvaluationEngine().Evaluate(expected, CertificationScope.All);

        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Equal(CertificationAccessComparisonResults.Missing, item.AccessComparisonResult));
        Assert.DoesNotContain(items, item => item.AccessCode == "723_TableroDeControl");
    }

    [Theory]
    [InlineData(ConnectorCaptureWarningCodes.AmbiguousAccess)]
    [InlineData(ConnectorCaptureWarningCodes.UnresolvedAccount)]
    [InlineData(ConnectorCaptureWarningCodes.IdentityResolutionError)]
    [InlineData(ConnectorCaptureWarningCodes.IncompleteCoverage)]
    [InlineData("CAPTURE_WARNING")]
    public void AmbiguousIncompleteOrLegacyWarningsDoNotProveAbsence(string code)
    {
        Assert.False(CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 1, new[] { code }));
        Assert.False(CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 2,
            new[] { ConnectorCaptureWarningCodes.UnmappedAccess, code }));
    }

    [Fact]
    public void MissingWarningRowsOrFailedRunCannotClaimCompleteAbsenceEvidence()
    {
        Assert.False(CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 0, 1, Array.Empty<string>()));
        Assert.False(CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
            ConnectorRunStatuses.CompletedWithWarnings, 1, 1,
            new[] { ConnectorCaptureWarningCodes.UnmappedAccess }));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(
            CreateSource(ConnectorRunStatuses.Failed, Guid.NewGuid(), 0)
                with { WarningCount = 1, AbsenceEvidenceComplete = true }));
    }

    private static CertificationEvidenceSourceResult CreateSource(
        string status,
        Guid? runId,
        int errorCount
    )
    {
        return new CertificationEvidenceSourceResult(
            ConnectorId: Guid.NewGuid(),
            ConnectorCode: "connector",
            ConnectorName: "Conector",
            ConnectorType: "Test",
            Status: status,
            RunId: runId,
            RecordsRead: 1,
            RecordsNormalized: 1,
            ErrorCount: errorCount,
            WarningCount: 0,
            CapturedAt: DateTimeOffset.UtcNow,
            Message: "Resultado",
            Inherited: false,
            IdentityCount: 1,
            AccountCount: 1,
            AssignmentCount: 1,
            TechnicalAccessCount: 1);
    }
}
