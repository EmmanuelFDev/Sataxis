using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [Theory, Trait("Category", "LiveConnector")]
    [InlineData("inheritancecatalogunrelated", true, false)]
    [InlineData("inheritancecatalogunrelatedaddress", true, true)]
    [InlineData("inheritancecatalogunrelatedcompany", true, true)]
    [InlineData("inheritancecatalogrelated", false, false)]
    public async Task SapCertificationCoverageDependsOnAccountCompositionDespiteCatalogWarnings(
        string mode, bool complete, bool masterDataWarning)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await SetSapCaptureModeAsync(fixture, mode);
        await using var db = fixture.CreateContext();
        var recipient = new ApplicationConnectorAccountRecipient
        {
            PersonId = await db.Persons.Select(x => x.Id).SingleAsync(),
            AccountTechnicalConnectionId = await db.AccountTechnicalConnections.Select(x => x.Id).SingleAsync(),
            BusinessApplicationConnectorId = await db.BusinessApplicationConnectors.Select(x => x.Id).SingleAsync()
        };
        db.Add(recipient); await db.SaveChangesAsync();
        await new TechnicalAccessAssignmentStateService(db).SynchronizePermissionJustificationsAsync(
            seed.AccountId, recipient.Id, seed.PermissionId,
            [TechnicalAccessAssignmentSourceContext.Justification("Manual", "sap-directo", "Asignación directa requerida")], "Prueba");
        await db.SaveChangesAsync();
        var scope = new CertificationScope(new HashSet<long>(), new HashSet<long> { seed.AccountId },
            new HashSet<long>(), new HashSet<long>(), new HashSet<long>(), new HashSet<long> { await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync() },
            new HashSet<long> { await db.BusinessApplications.Select(x => x.Id).SingleAsync() }, new HashSet<long>(), new HashSet<long>(), new HashSet<string>(), true, true, true, true, true);
        var capture = SapCapture(db);
        var evidence = await capture.PrepareCertificationEvidenceAsync(scope);
        db.ChangeTracker.Clear();
        var source = Assert.Single(evidence.Sources);
        Assert.True(evidence.Succeeded); Assert.Equal(0, source.ErrorCount);
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source));
        Assert.Equal(complete, CertificationEvidenceSourceEvaluator.ProvesAbsence(source, seed.AccountId));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(source, long.MaxValue));
        var warnings = await db.ConnectorSyncWarnings.Select(x => x.Code).ToArrayAsync();
        Assert.Contains(ConnectorCaptureWarningCodes.SapRoleCompositionInconsistent, warnings);
        Assert.Equal(masterDataWarning, warnings.Contains(ConnectorCaptureWarningCodes.SapUnrelatedMasterDataWarning));
        using var snapshot = JsonDocument.Parse((await db.ConnectorRawSnapshots.SingleAsync()).ContentJson);
        Assert.Equal(complete, snapshot.RootElement.GetProperty("completeAccountIds").EnumerateArray().Any(x => x.GetInt64() == seed.AccountId));
        var certification = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            PartialUpdateSqlFixture.Audit(db), capture, null!, PartialUpdateSqlFixture.CurrentUser());
        var facts = await (Task<IReadOnlyList<CertificationAccessFact>>)typeof(CertificationCampaignApplicationService)
            .GetMethod("BuildFactsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(certification, [scope, evidence, CancellationToken.None, null])!;
        var evaluation = Assert.Single(new CertificationEvaluationEngine().Evaluate(facts, scope)
            .Where(x => x.AccountId == seed.AccountId && x.AccessKind == "TechnicalPermission" && x.AccessId == seed.PermissionId));
        Assert.Equal(complete ? "Missing" : "NotEvaluable", evaluation.AccessComparisonResult);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
