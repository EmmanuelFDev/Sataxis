using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCertificationShowsInheritedChildrenOnTheirCompositeWithoutEvaluatingThem()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        long parentId;
        await using (var db = fixture.CreateContext())
        {
            var permission = await db.TechnicalPermissions.SingleAsync();
            var connectionId = await db.Connectors.Select(x => x.TechnicalConnectionId).SingleAsync();
            var resource = new TechnicalAccessResource { Code = "PADRE", TechnicalConnectionId = connectionId,
                ResourceType = TechnicalAccessResourceTypes.PlatformRole, ExternalReferenceType = "SapRole", ExternalReference = "Z_P1" };
            db.Add(resource); await db.SaveChangesAsync();
            var parent = new TechnicalRole { Code = "PADRE", Name = "Compuesto SAP", ConnectorId = permission.ConnectorId,
                BusinessApplicationId = permission.BusinessApplicationId, TechnicalAccessResourceId = resource.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly, Action = permission.Action,
                AccessMechanismId = permission.AccessMechanismId };
            db.Add(parent); await db.SaveChangesAsync(); parentId = parent.Id;
        }
        await SetSapCaptureModeAsync(fixture, "inheritance");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Herencia informativa del padre"));
        await using var verify = fixture.CreateContext();
        var capture = await verify.ConnectorRuns.SingleAsync();
        var facts = await SapCertificationFactsAsync(verify, capture);
        var parentFact = Assert.Single(facts.Where(x => x.AccountId == seed.AccountId && x.AccessKind == "TechnicalRole" && x.AccessId == parentId));
        Assert.Contains("Herencia informativa del compuesto Z_P1", parentFact.EvidenceInformation);
        Assert.Contains("Z_ROL (20260101–99991231)", parentFact.EvidenceInformation);
        Assert.DoesNotContain("Z_P2", parentFact.EvidenceInformation);
        var expectedParent = parentFact with { RecipientResolution = null,
            ExpectedSources = [new CertificationAccessSource("SecurityMatrix", 1, "M", "Matriz", "Padre requerido", "Required")] };
        var children = facts.Where(x => x.AccountId == seed.AccountId && x.AccessKind == "TechnicalPermission");
        var evaluation = Assert.Single(new CertificationEvaluationEngine().Evaluate(children.Append(expectedParent), CertificationScope.All));
        Assert.Equal("Compliant", evaluation.AccessComparisonResult);
        Assert.Contains("Herencia informativa", evaluation.EvaluationExplanation);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }
}
