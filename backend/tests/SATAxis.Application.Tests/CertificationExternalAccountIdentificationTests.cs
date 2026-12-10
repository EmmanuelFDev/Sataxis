using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationExternalAccountIdentificationTests
{
    private static readonly Guid Connector = Guid.Parse("51b49985-2246-517f-adff-5d32bce558e0");
    private static readonly Guid Account = Guid.Parse("037e5172-11f7-5a3d-8e1e-c1decca48042");

    [Fact]
    public void ThirteenExpectedAccessesKeepOneIdentificationIncidentAndNeverRecommendGranting()
    {
        var facts = Enumerable.Range(1, 13).Select(index =>
            CertificationExternalAccountIdentification.Classify(Fact() with
            {
                AccessId = index, AccessCode = $"PERM-{index}", BusinessApplicationId = index,
                RecipientResolution = Recipient() with { BusinessApplicationId = Guid.NewGuid() }
            }, Source())).ToArray();
        var evaluations = new CertificationEvaluationEngine().Evaluate(facts, CertificationScope.All);
        Assert.Equal(13, evaluations.Count);
        Assert.All(evaluations, evaluation =>
        {
            Assert.Equal("NotEvaluable", evaluation.AccessComparisonResult);
            Assert.Equal(CertificationEvaluationReasonCodes.ExternalAccountNotIdentified, evaluation.EvaluationReasonCode);
            Assert.False(evaluation.EvidenceAvailable);
            Assert.Equal("ResolveExternalIdentity", evaluation.Recommendation);
            Assert.Contains("fsosa_pr1", evaluation.EvaluationExplanation);
            Assert.Contains("Windows AD Nova.com.ar", evaluation.EvaluationExplanation);
            Assert.Contains("posición", evaluation.EvaluationExplanation);
        });
        var incident = Assert.Single(CertificationRunIncidentProjector.Project(evaluations, []));
        Assert.Equal("Cuenta externa no identificada", incident.Incident.Title);
        Assert.Equal(13, incident.Incident.AffectedAccessCount);
        Assert.Contains("ámbito", incident.NextStep);
        var metrics = CertificationPersonResultSemantics.Consolidate(evaluations.Select(evaluation =>
            new CertificationPersonAccessOutcome(evaluation.AccessComparisonResult, evaluation.EvaluationReasonCode, evaluation.AccessKind)));
        Assert.Equal(13, metrics.NotEvaluableCount);
        Assert.Equal(0, metrics.EvaluatedCount);
        Assert.Equal(0, metrics.FindingCount);
        Assert.False(metrics.EvidenceComplete);
        Assert.Empty(CertificationSourceCoverageProjector.Project(
            [new(149, 284, 99, 1, Connector, "fsosa_pr1", "Otra Aplicación del mismo Conector", "Windows AD", "Windows AD Nova.com.ar")],
            [Source()], evaluations));
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("Ambiguous")]
    [InlineData("ConfigurationMissing")]
    public void MissingAndAmbiguousRecipientsKeepTheirOriginalReason(string status)
    {
        var reason = status == "Missing" ? CertificationEvaluationReasonCodes.MissingRecipientAccount
            : status == "Ambiguous" ? CertificationEvaluationReasonCodes.AmbiguousRecipientAccount
            : CertificationEvaluationReasonCodes.MissingApplicationConnector;
        var original = Fact() with { RecipientResolution = Recipient() with { Status = status, ReasonCode = reason }, EvaluationReasonCode = reason };
        Assert.Same(original, CertificationExternalAccountIdentification.Classify(original, Source()));
        var result = Assert.Single(new CertificationEvaluationEngine().Evaluate([original], CertificationScope.All));
        Assert.Equal(reason, result.EvaluationReasonCode);
        Assert.Equal("ResolveRecipientAccount", result.Recommendation);
    }

    [Theory]
    [InlineData("Verified")]
    [InlineData("NaturalKeyVerified")]
    [InlineData("PendingResolution")]
    [InlineData("Conflict")]
    [InlineData("Recreated")]
    [InlineData("TechnicalError")]
    public void AnotherFrozenIdentityStatusDoesNotInventANotFoundCause(string identityStatus)
    {
        var fact = Fact() with { RecipientResolution = Recipient() with { AccountTechnicalConnectionResolutionStatus = identityStatus } };
        Assert.Same(fact, CertificationExternalAccountIdentification.Classify(fact, Source()));
    }

    [Theory]
    [InlineData("Failed")]
    [InlineData("CompletedWithErrors")]
    [InlineData("Sin objetivos")]
    public void FailedOrInapplicableCaptureKeepsItsEvidenceFailure(string status)
    {
        var original = Fact();
        Assert.Same(original, CertificationExternalAccountIdentification.Classify(original, Source() with { Status = status }));
        Assert.Same(original, CertificationExternalAccountIdentification.Classify(original, Source() with { ErrorCount = 1 }));
        Assert.Same(original, CertificationExternalAccountIdentification.Classify(original, Source() with { RunId = null }));
        Assert.Same(original, CertificationExternalAccountIdentification.Classify(original, Source() with { ConnectorId = Guid.NewGuid() }));
        Assert.Same(original, CertificationExternalAccountIdentification.Classify(original, null));
    }

    [Fact]
    public void KnownIdentifierObservedEvidenceAndOtherExplicitCausesRemainAuthoritative()
    {
        var original = Fact();
        var known = original with { RecipientResolution = Recipient() with { ExternalAccountId = "S-1-5-21-100" } };
        Assert.Same(known, CertificationExternalAccountIdentification.Classify(known, Source()));
        var absence = known with { ExternalAccountAbsenceConfirmed = true };
        Assert.Same(absence, CertificationExternalAccountIdentification.Classify(absence, Source()));
        Assert.Equal("ExternalAccountAbsent", Assert.Single(new CertificationEvaluationEngine().Evaluate([absence], CertificationScope.All)).EvaluationReasonCode);
        var captured = original with { EvidenceAvailable = true };
        Assert.Same(captured, CertificationExternalAccountIdentification.Classify(captured, Source()));
        var observed = original with { ObservedSources = [new("PlatformConnector", 1, 1, "SID", "Conector", DateTimeOffset.UtcNow, "referencia")] };
        Assert.Same(observed, CertificationExternalAccountIdentification.Classify(observed, Source()));
        var changed = original with { EvaluationReasonCode = "AccountDiscoveryDependencyChanged" };
        Assert.Same(changed, CertificationExternalAccountIdentification.Classify(changed, Source()));
        var ambiguous = original with { RecipientResolution = Recipient() with { CandidateCount = 2 } };
        Assert.Same(ambiguous, CertificationExternalAccountIdentification.Classify(ambiguous, Source()));
    }

    [Fact]
    public void HistoricalProjectionUsesBothFrozenSnapshotsWithoutChangingPersistedEvidence()
    {
        var evaluation = Assert.Single(new CertificationEvaluationEngine().Evaluate([Fact()], CertificationScope.All));
        var item = Assert.Single(CertificationItemBuilder.Build(1,
            new CertificationCampaignRun { Id = 1, EvaluationVersion = CertificationEvaluationVersions.Current },
            [evaluation], DateTimeOffset.UtcNow));
        var originalEvidence = item.AccessEvaluationEvidenceJson;
        var originalExplanation = item.EvaluationExplanation;
        var projected = CertificationEvaluationProjector.Project(item, [Source()]);
        Assert.Equal("ExternalAccountNotIdentified", projected.EvaluationReasonCode);
        Assert.Equal("NotEvaluable", projected.AccessComparisonResult);
        Assert.Equal("ResolveExternalIdentity", projected.Recommendation);
        Assert.Contains(originalExplanation, projected.EvaluationExplanation);
        Assert.Equal(originalEvidence, item.AccessEvaluationEvidenceJson);
        Assert.Equal(originalExplanation, item.EvaluationExplanation);
        Assert.Equal("MissingSourceEvidence", CertificationEvaluationProjector.Project(item).EvaluationReasonCode);
        Assert.Equal("MissingSourceEvidence", CertificationEvaluationProjector.Project(item, [Source() with { Status = "Failed" }]).EvaluationReasonCode);
        var roundTrip = Assert.Single(CertificationItemBuilder.Build(1,
            new CertificationCampaignRun { Id = 2, EvaluationVersion = CertificationEvaluationVersions.Current },
            [projected], DateTimeOffset.UtcNow));
        Assert.Equal("ExternalAccountNotIdentified", CertificationEvaluationProjector.Project(roundTrip).EvaluationReasonCode);
    }

    [Theory]
    [InlineData("AccountDiscoveryDependencyChanged")]
    [InlineData("AccountDiscoveryAmbiguousExternalAccounts")]
    public void DiscoveryIdentityProblemsKeepPriorityOverTheAccountIdentificationTitle(string reason)
    {
        var evaluation = Assert.Single(new CertificationEvaluationEngine().Evaluate(
            [CertificationExternalAccountIdentification.Classify(Fact(), Source())], CertificationScope.All));
        var discovery = evaluation with { CanonicalKey = "discovery", AccessKind = "AccountDiscovery", AccountId = null,
            RecipientResolution = null, AccessCode = $"DISCOVERY_{Connector:N}", EvaluationReasonCode = reason };
        var incident = Assert.Single(CertificationRunIncidentProjector.Project([evaluation, discovery], []));
        Assert.Equal(reason, incident.Incident.ReasonCode);
        Assert.Equal("Incidencia de descubrimiento de Cuentas", incident.Incident.Title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HistoricalRunPersonAndReportReadTheSameFrozenCauseWithoutRewritingItems(bool captureAvailable)
    {
        // Se prueba presentación y deserialización; no se acredita ningún contrato relacional con InMemory.
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-identification-presentation-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var person = new Person { Id = 149, FirstName = "Federico", LastName = "Sosa", EmployeeNumber = "SATAXIS-TEST-0154" };
        var run = new CertificationCampaignRun
        {
            Id = 2, CertificationCampaignId = 1, RunNumber = "RUN-IDENTITY", Status = "PendingVerification",
            EvaluationVersion = CertificationEvaluationVersions.Current,
            EvidenceSourcesJson = JsonSerializer.Serialize(new[] { captureAvailable ? Source() : Source() with { Status = "Failed" } }),
            ScopeSnapshotJson = JsonSerializer.Serialize(new
            {
                personContexts = new[] { new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
                    person.FullName, person.EmployeeNumber, DateTimeOffset.UtcNow, [], [], []) },
                technicalScopeApplications = new[] { new CertificationHierarchyTechnicalApplication(1, "AD", "Windows AD",
                    1, "452-Intranet", "452-Intranet", [Connector]) }
            })
        };
        var items = CertificationItemBuilder.Build(1, run, new CertificationEvaluationEngine().Evaluate(
            Enumerable.Range(1, 13).Select(index => Fact() with { AccessId = index, AccessCode = $"PERM-{index}" }),
            CertificationScope.All), DateTimeOffset.UtcNow).ToArray();
        for (var index = 0; index < items.Length; index++) items[index].Id = index + 1;
        var originalEvidence = items.Select(item => item.AccessEvaluationEvidenceJson).ToArray();
        var originalExplanations = items.Select(item => item.EvaluationExplanation).ToArray();
        db.AddRange(person, run, new CertificationCampaign { Id = 1, Code = "CRT-IDENTITY", Name = "Cajeros" },
            new Account { Id = 284, PublicId = Account, PersonId = person.Id, TechnicalPlatformId = 1, Username = "fsosa_pr1" },
            new TechnicalPlatform { Id = 1, Code = "AD", Name = "Windows AD" },
            new BusinessApplication { Id = 1, Code = "452-Intranet", Name = "452-Intranet" });
        db.CertificationItems.AddRange(items);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, PartialUpdateSqlFixture.CurrentUser());
        var detail = await service.GetRunAsync(run.PublicId);
        var personDetail = await service.GetPersonAccessDetailAsync(run.PublicId, person.PublicId);
        Assert.NotNull(detail);
        Assert.NotNull(personDetail);
        var reason = captureAvailable ? "ExternalAccountNotIdentified" : "MissingSourceEvidence";
        var title = captureAvailable ? "Cuenta externa no identificada" : "Evidencia del Conector incompleta";
        Assert.Equal(13, detail.Evaluations.Count);
        Assert.Equal(13, personDetail.Accesses.Count);
        Assert.All(detail.Evaluations.Concat(personDetail.Accesses), evaluation =>
        {
            Assert.Equal(reason, evaluation.EvaluationReasonCode);
            Assert.Equal("NotEvaluable", evaluation.AccessComparisonResult);
        });
        Assert.Equal(title, Assert.Single(detail.Incidents!).Incident.Title);
        Assert.Equal(title, Assert.Single(personDetail.Incidents!).Title);
        Assert.Equal(13, personDetail.PersonResult.Metrics.NotEvaluableCount);
        Assert.Equal(0, personDetail.PersonResult.Metrics.FindingCount);

        var report = new ReportService(db);
        typeof(ReportService).GetField("_reportTimeZone", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(report, TimeZoneInfo.Utc);
        var method = typeof(ReportService).GetMethod("BuildCertificationRowsAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var rows = await (Task<List<Dictionary<string, string>>>)method.Invoke(report,
            [new Dictionary<string, string> { ["runId"] = run.PublicId.ToString() }, null, null, 100, CancellationToken.None, null])!;
        Assert.Equal(13, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal("Acceso no evaluable", row["tipo_fila"]);
            Assert.Equal("NotEvaluable", row["resultado_codigo"]);
            Assert.Equal("fsosa_pr1", row["cuenta"]);
            Assert.Equal("Windows AD Nova.com.ar", row["conector"]);
            Assert.Equal(captureAvailable ? "Cuenta externa no identificada" : "Fuente de evidencia incompleta", row["motivo_cobertura"]);
            if (captureAvailable) Assert.Contains("identificar la Cuenta externa", row["accion_recomendada"]);
            else Assert.Contains("Reintentar", row["accion_recomendada"]);
        });
        Assert.False(db.ChangeTracker.HasChanges());
        var reread = await db.CertificationItems.AsNoTracking().OrderBy(item => item.Id).ToArrayAsync();
        Assert.Equal(originalEvidence, reread.Select(item => item.AccessEvaluationEvidenceJson));
        Assert.Equal(originalExplanations, reread.Select(item => item.EvaluationExplanation));
    }

    private static CertificationAccessFact Fact() => new(149, 284, null, null, null, 1, 1,
        CertificationAccessKinds.TechnicalPermission, 68, "AD - 452_Intranet", "AD - 452_Intranet", "Medium", false,
        [new("FormalPositionRole", 1, "Cajero", "Cajero", "Requerido por posición", CertificationExpectedStates.Required)], [],
        EvidenceAvailable: false, RecipientResolution: Recipient());

    private static CertificationRecipientResolutionSnapshot Recipient() => new("Resolved", "", Guid.NewGuid(),
        "452-Intranet", "452-Intranet", Connector, "AD_NOVA", "Windows AD Nova.com.ar", 1, Account, "fsosa_pr1",
        "NotFound", "", "SID", "ambito-congelado");

    private static CertificationEvidenceSourceResult Source() => new(Connector, "AD_NOVA", "Windows AD Nova.com.ar", "LDAP",
        "CompletedWithWarnings", Guid.NewGuid(), 52, 52, 0, 3, DateTimeOffset.UtcNow, "52 de 53 Cuentas cubiertas",
        AbsenceEvidenceComplete: false, TargetAccountCount: 53, AbsenceAccountIds: [1]);
}
