using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Access;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [Theory, Trait("Category", "LiveConnector")]
    [InlineData(false, false, "inheritance")]
    [InlineData(false, true, "inheritance")]
    [InlineData(true, false, "inheritance")]
    [InlineData(false, false, "inheritancemixed")]
    [InlineData(true, false, "inheritancemixed")]
    [InlineData(true, true, "inheritancemixed")]
    [InlineData(false, false, "inheritancecoincident")]
    [InlineData(true, false, "inheritancecoincident")]
    [InlineData(true, true, "inheritancecoincident")]
    public async Task SapProjectionEvaluatesOnlyDirectAssignmentsAndKeepsInheritanceInformational(bool roleTarget, bool desired, string mode)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        var targetId = seed.PermissionId;
        await using (var db = fixture.CreateContext())
        {
            var permission = await db.TechnicalPermissions.SingleAsync();
            if (roleTarget)
            {
                permission.IsDeleted = true;
                var role = new TechnicalRole { Code = "SAP-CHILD", Name = "Hijo SAP", ConnectorId = permission.ConnectorId,
                    BusinessApplicationId = permission.BusinessApplicationId, TechnicalAccessResourceId = permission.TechnicalAccessResourceId,
                    MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                    DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                    Action = permission.Action, AccessMechanismId = permission.AccessMechanismId };
                db.Add(role); await db.SaveChangesAsync(); targetId = role.Id;
                db.Add(new TechnicalRoleOperation { TechnicalRoleId = targetId, OperationType = "Revoke",
                    ConfigurationSource = "Override", ExecutionMode = "Automatic", TargetScope = "RoleOnly" });
            }
            if (desired)
            {
                var state = new TechnicalAccessAssignmentStateService(db);
                var justification = TechnicalAccessAssignmentSourceContext.Justification("Manual", "sap-directo", "Asignación directa independiente");
                if (roleTarget) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, null, targetId, [justification], "Prueba");
                else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, null, targetId, [justification], "Prueba");
            }
            var connector = await db.Connectors.SingleAsync(); connector.ReadOnlyMode = false; connector.SupportsRemediation = true;
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = "Revoke", ExecutionMode = "Automatic" });
            db.Add(new ApplicationConnectorAccountRecipient { PersonId = await db.Persons.Select(x => x.Id).SingleAsync(),
                AccountTechnicalConnectionId = await db.AccountTechnicalConnections.Select(x => x.Id).SingleAsync(),
                BusinessApplicationConnectorId = await db.BusinessApplicationConnectors.Select(x => x.Id).SingleAsync() });
            await db.SaveChangesAsync();
        }
        await SetSapCaptureModeAsync(fixture, mode);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Proyección heredada"));
        await using var verify = fixture.CreateContext();
        var capture = await verify.ConnectorRuns.OrderByDescending(x => x.Id).FirstAsync();
        var reconciliation = await ReconcileSapAsync(verify, capture.Id);
        var direct = mode is "inheritancemixed" or "inheritancecoincident";
        var comparisons = await verify.AccessReconciliationResults.Where(x => x.AccessReconciliationRunId == reconciliation.Id
            && x.AccountId == seed.AccountId && (roleTarget ? x.TechnicalRoleId == targetId : x.TechnicalPermissionId == targetId)).ToArrayAsync();
        if (desired || direct)
        {
            var result = Assert.Single(comparisons);
            Assert.Equal(desired ? direct ? "Match" : "MissingRequiredAccess" : "UnauthorizedAccess", result.ResultType);
            Assert.Equal(direct, result.DetectedTechnicalAccessId.HasValue);
            Assert.Contains("Z_P1 (20260101–99991231)", result.Details);
            Assert.Contains("Z_P2", result.Details);
        }
        else Assert.Empty(comparisons);
        Assert.Equal(roleTarget && (desired || direct) ? 1 : 0, await verify.AccountTechnicalRoleAssignments.CountAsync());
        Assert.Equal(!roleTarget && (desired || direct) ? 1 : 0, await verify.AccountTechnicalPermissionAssignments.CountAsync());
        Assert.Equal(roleTarget && direct, await verify.AccountTechnicalRoleAssignments.AnyAsync(x => x.ObservedState == "Present"));
        Assert.Equal(!roleTarget && direct, await verify.AccountTechnicalPermissionAssignments.AnyAsync(x => x.ObservedState == "Present"));

        var facts = await SapCertificationFactsAsync(verify, capture);
        var targetFacts = facts.Where(x => x.AccountId == seed.AccountId && x.AccessId == targetId
            && x.AccessKind == (roleTarget ? "TechnicalRole" : "TechnicalPermission")).ToArray();
        var fact = Assert.Single(targetFacts.Where(x => x.ExpectedSources.Count == 0));
        if (desired) Assert.Equal(direct ? "Compliant" : "Missing",
            Assert.Single(new CertificationEvaluationEngine().Evaluate(targetFacts, CertificationScope.All)).AccessComparisonResult);
        Assert.True(fact.ObservedIdentityVerified); Assert.True(fact.EvidenceAvailable);
        Assert.Empty(fact.ExpectedSources);
        if (direct)
        {
            var source = Assert.Single(fact.ObservedSources);
            Assert.Equal("PlatformConnector", source.SourceType);
            Assert.Contains("Z_P1", source.SourceName); Assert.Contains("20260101–99991231", source.SourceName);
            var evaluation = Assert.Single(new CertificationEvaluationEngine().Evaluate([fact], CertificationScope.All));
            Assert.Equal("Excess", evaluation.AccessComparisonResult); Assert.Equal("RevokeOrJustify", evaluation.Recommendation);
        }
        else
        {
            Assert.Empty(fact.ObservedSources);
            Assert.Contains("Herencia informativa", fact.EvidenceInformation);
            Assert.Empty(new CertificationEvaluationEngine().Evaluate([fact], CertificationScope.All));
        }
        // Una política independiente se compara sólo con asignaciones directas.
        foreach (var policy in new[] { "Required", "Forbidden" })
        {
            var governedFact = fact with { RecipientResolution = null,
                ExpectedSources = [new CertificationAccessSource("SecurityMatrix", 1, "M", "Matriz", "Política de prueba", policy)] };
            var evaluations = new CertificationEvaluationEngine().Evaluate([governedFact], CertificationScope.All);
            if (policy == "Forbidden" && !direct) { Assert.Empty(evaluations); continue; }
            var governed = Assert.Single(evaluations);
            Assert.Equal(policy == "Required" ? direct ? "Compliant" : "Missing" : "Forbidden", governed.AccessComparisonResult);
            Assert.Contains("Herencia informativa", governed.EvaluationExplanation);
        }
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());

        if (!desired && direct)
        {
            var deviation = await verify.AccessDeviations.SingleAsync(x => x.AccessReconciliationRunId == reconciliation.Id
                && (roleTarget ? x.TechnicalRoleId == targetId : x.TechnicalPermissionId == targetId));
            var service = new AccessRemediationTaskService(verify, PartialUpdateSqlFixture.Audit(verify), null!, PartialUpdateSqlFixture.CurrentUser());
            var request = new CreateAccessRemediationRequest(deviation.PublicId, null, null,
                roleTarget ? "GovernedRoleRevoke" : "GovernedPermissionRevoke", "Revoke", IsAutomatic: true);
            await service.CreateAsync(request);
            await service.CreateAsync(request);
            Assert.Single(await verify.AccessRemediationTasks.ToArrayAsync());
        }
    }

    [Theory, Trait("Category", "LiveConnector")]
    [InlineData("Required", "MissingRequiredAccess")]
    [InlineData("Allowed", "Match")]
    [InlineData("Forbidden", "Match")]
    public async Task SapProjectionMatrixDoesNotCountInheritedAccessAsDirectMembership(string expected, string outcome)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture); await SetSapCaptureModeAsync(fixture, "inheritance");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Matriz SAP"));
        await using var verify = fixture.CreateContext();
        var group = new MatrixGroup { Code = "SAP", Name = "SAP" }; verify.Add(group); await verify.SaveChangesAsync();
        var matrix = new SecurityMatrix { Code = "SAP", Name = "Matriz SAP", MatrixGroupId = group.Id }; verify.Add(matrix); await verify.SaveChangesAsync();
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Approved };
        verify.Add(version); await verify.SaveChangesAsync();
        verify.Add(new ApplicationConnectorAccountRecipient { PersonId = await verify.Persons.Select(x => x.Id).SingleAsync(),
            AccountTechnicalConnectionId = await verify.AccountTechnicalConnections.Select(x => x.Id).SingleAsync(),
            BusinessApplicationConnectorId = await verify.BusinessApplicationConnectors.Select(x => x.Id).SingleAsync() });
        verify.Add(new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1,
            AccountId = seed.AccountId, TechnicalPermissionId = seed.PermissionId, ExpectedAccessType = expected });
        await verify.SaveChangesAsync();
        var capture = await verify.ConnectorRuns.SingleAsync();
        var run = new AccessReconciliationRun { RunNumber = Guid.NewGuid().ToString("N"), Status = "Running" };
        verify.Add(run); await verify.SaveChangesAsync();
        await new AccessReconciliationEngine(verify).ExecuteAsync(run, matrix.Id, version.Id, capture.Id, default);
        var result = await verify.AccessReconciliationResults.SingleAsync(x => x.TechnicalPermissionId == seed.PermissionId);
        Assert.Equal(outcome, result.ResultType); Assert.Null(result.DetectedTechnicalAccessId);
        Assert.Contains("Z_P1", result.Details);
        Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapProjectionPartialReadCannotInferAbsenceOrCloseEarlierExcess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        using var scenario = new SapProjectionScenario();
        await SetSapCaptureModeAsync(fixture, "projectionstate", scenario.Username);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Presencia inicial"));
        long excessId;
        await using (var db = fixture.CreateContext())
        {
            var run = await ReconcileSapAsync(db, await db.ConnectorRuns.Select(x => x.Id).SingleAsync());
            excessId = (await db.AccessDeviations.SingleAsync(x => x.AccessReconciliationRunId == run.Id && x.TechnicalPermissionId == seed.PermissionId)).Id;
        }
        scenario.Set("inheritanceorphan");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Origen sin resolver"));
        await using (var db = fixture.CreateContext())
        {
            var run = await ReconcileSapAsync(db, await db.ConnectorRuns.OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync());
            Assert.Equal("NotEvaluable", (await db.AccessReconciliationResults.SingleAsync(x => x.AccessReconciliationRunId == run.Id && x.TechnicalPermissionId == seed.PermissionId)).ResultType);
            Assert.Equal("Open", (await db.AccessDeviations.SingleAsync(x => x.Id == excessId)).Status);
        }
        scenario.Set("inheritance");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Ausencia directa con herencia conservada"));
        await using (var db = fixture.CreateContext())
        {
            var run = await ReconcileSapAsync(db, await db.ConnectorRuns.OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync());
            Assert.Equal("Match", (await db.AccessReconciliationResults.SingleAsync(x => x.AccessReconciliationRunId == run.Id && x.TechnicalPermissionId == seed.PermissionId)).ResultType);
            Assert.Equal("Closed", (await db.AccessDeviations.SingleAsync(x => x.Id == excessId)).Status);
            Assert.Equal("SapRoleCompositeAssignment", (await db.DetectedTechnicalAccesses
                .Where(x => x.TechnicalPermissionId == seed.PermissionId).OrderByDescending(x => x.Id).FirstAsync()).Source);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapProjectionRejectsEvidenceAfterExternalIdentityChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new AccountTechnicalPermissionAssignment { AccountId = seed.AccountId, TechnicalPermissionId = seed.PermissionId, DesiredState = "Present" });
            await db.SaveChangesAsync();
        }
        await SetSapCaptureModeAsync(fixture, "inheritance");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Identidad original"));
        await using var verify = fixture.CreateContext();
        (await verify.AccountTechnicalConnections.SingleAsync()).ExternalAccountId = "001:OTRO"; await verify.SaveChangesAsync();
        var capture = await verify.ConnectorRuns.SingleAsync();
        var run = await ReconcileSapAsync(verify, capture.Id);
        Assert.Equal("NotEvaluable", (await verify.AccessReconciliationResults.SingleAsync(x => x.AccessReconciliationRunId == run.Id && x.TechnicalPermissionId == seed.PermissionId)).ResultType);
        var facts = await SapCertificationFactsAsync(verify, capture);
        var fact = Assert.Single(facts.Where(x => x.AccessKind == "TechnicalPermission" && x.AccessId == seed.PermissionId));
        Assert.False(fact.ObservedIdentityVerified);
        var required = fact with { RecipientResolution = null,
            ExpectedSources = [new CertificationAccessSource("SecurityMatrix", 1, "M", "Matriz", "Directo requerido", "Required")] };
        Assert.Equal("NotEvaluable", Assert.Single(new CertificationEvaluationEngine().Evaluate([required], CertificationScope.All)).AccessComparisonResult);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapProjectionCompleteAccountCannotCloseDeviationOfAnUnseenAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        using var scenario = new SapProjectionScenario();
        await SetSapCaptureModeAsync(fixture, "projectionstate", scenario.Username);
        long otherId, deviationId;
        await using (var db = fixture.CreateContext())
        {
            var original = await db.Accounts.SingleAsync();
            var other = new Account { Username = "FUERA", TechnicalPlatformId = original.TechnicalPlatformId, PersonId = original.PersonId };
            db.Add(other); await db.SaveChangesAsync(); otherId = other.Id;
            db.Add(new AccountTechnicalPermissionAssignment { AccountId = otherId, TechnicalPermissionId = seed.PermissionId,
                DesiredState = "Absent", ObservedState = "Present", LastObservedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            // Primer exceso dentro del mismo alcance de Conector, conservado luego al faltar cobertura de FUERA.
        }
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lectura de JPEREZ"));
        await using (var db = fixture.CreateContext())
        {
            var capture = await db.ConnectorRuns.SingleAsync();
            // Evidencia histórica acotada de FUERA, para sembrar un exceso previo sin alterar el proveedor.
            var link = await db.AccountTechnicalConnections.SingleAsync();
            db.Add(new AccountTechnicalConnection { AccountId = otherId, ConnectorId = link.ConnectorId,
                TechnicalConnectionId = link.TechnicalConnectionId, ExternalAccountId = "001:FUERA",
                ExternalAccountIdType = "SapClientUserName", ResolutionStatus = "NaturalKeyVerified" });
            var account = await db.Accounts.SingleAsync(x => x.Id == otherId);
            var sample = await db.DetectedTechnicalAccesses.SingleAsync(x => x.AccountId == seed.AccountId && x.TechnicalPermissionId == seed.PermissionId);
            db.Add(new DetectedAccount { ConnectorRunId = capture.Id, AccountId = otherId, PersonId = account.PersonId,
                ExternalId = "001:FUERA", Username = "FUERA" });
            db.Add(new DetectedTechnicalAccess { ConnectorRunId = capture.Id, AccountId = otherId, PersonId = account.PersonId,
                TechnicalPermissionId = seed.PermissionId, BusinessApplicationId = sample.BusinessApplicationId,
                TechnicalPlatformId = sample.TechnicalPlatformId, ExternalTechnicalAccessId = "Z_ROL", Source = "SapRole" });
            await db.SaveChangesAsync();
            var first = await ReconcileSapAsync(db, capture.Id);
            deviationId = (await db.AccessDeviations.SingleAsync(x => x.AccessReconciliationRunId == first.Id && x.AccountId == otherId)).Id;
        }
        scenario.Set("captureempty");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Sólo JPEREZ completo"));
        await using var verify = fixture.CreateContext();
        var latest = await verify.ConnectorRuns.OrderByDescending(x => x.Id).FirstAsync();
        using var snapshot = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync(x => x.ConnectorRunId == latest.Id)).ContentJson);
        Assert.Contains(seed.AccountId, snapshot.RootElement.GetProperty("completeAccountIds").EnumerateArray().Select(x => x.GetInt64()));
        Assert.DoesNotContain(otherId, snapshot.RootElement.GetProperty("completeAccountIds").EnumerateArray().Select(x => x.GetInt64()));
        var run = await ReconcileSapAsync(verify, latest.Id);
        Assert.Equal("NotEvaluable", (await verify.AccessReconciliationResults.SingleAsync(x => x.AccessReconciliationRunId == run.Id && x.AccountId == otherId)).ResultType);
        Assert.Equal("Open", (await verify.AccessDeviations.SingleAsync(x => x.Id == deviationId)).Status);
    }

    private static async Task<AccessReconciliationRun> ReconcileSapAsync(SataxisDbContext db, long captureId)
    {
        var run = new AccessReconciliationRun { RunNumber = Guid.NewGuid().ToString("N"), Status = "Running" };
        db.Add(run); await db.SaveChangesAsync();
        await new AccessReconciliationEngine(db).ExecuteAsync(run, null, null, captureId, default);
        return run;
    }

    private sealed class SapProjectionScenario : IDisposable
    {
        public string Username { get; } = Guid.NewGuid().ToString("N");
        private string Path => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SATAxisSapProjection_" + Username + ".mode");
        public SapProjectionScenario() => Set("inspect");
        public void Set(string mode) => File.WriteAllText(Path, mode);
        public void Dispose() => File.Delete(Path);
    }

    private static async Task<IReadOnlyList<CertificationAccessFact>> SapCertificationFactsAsync(SataxisDbContext db, ConnectorRun capture)
    {
        var connector = await db.Connectors.SingleAsync();
        using var snapshot = JsonDocument.Parse((await db.ConnectorRawSnapshots.SingleAsync(x => x.ConnectorRunId == capture.Id)).ContentJson);
        var completeIds = snapshot.RootElement.GetProperty("completeAccountIds").EnumerateArray().Select(x => x.GetInt64()).ToArray();
        var evidence = new CertificationEvidencePreparationResult(true, DateTimeOffset.UtcNow,
            [new CertificationEvidenceSourceResult(connector.PublicId, connector.Code, connector.Name, "SAP",
                capture.Status, capture.PublicId, 1, 1, 0, 0, DateTimeOffset.UtcNow, "Captura SAP parcial",
                AbsenceEvidenceComplete: false, AbsenceAccountIds: completeIds)], [], []);
        var service = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            PartialUpdateSqlFixture.Audit(db), null!, null!, PartialUpdateSqlFixture.CurrentUser());
        var method = typeof(CertificationCampaignApplicationService).GetMethod("BuildFactsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return await Assert.IsAssignableFrom<Task<IReadOnlyList<CertificationAccessFact>>>(
            method.Invoke(service, [CertificationScope.All, evidence, CancellationToken.None, null]));
    }
}
