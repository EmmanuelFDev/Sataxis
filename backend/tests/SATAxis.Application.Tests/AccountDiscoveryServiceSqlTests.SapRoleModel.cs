using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [Theory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapPhysicalParentOnlyEvaluatesDirectChildAgainstItsIndependentAuthorization(bool authorizeChild)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        using var scenario = new SapProjectionScenario(); scenario.Set("inheritancemodel");
        await SetSapCaptureModeAsync(fixture, "projectionstate", scenario.Username);
        long parentId, childId, siblingId, matrixId, versionId;
        await using (var db = fixture.CreateContext())
        {
            var old = await db.TechnicalPermissions.SingleAsync(); old.IsDeleted = true;
            var connectionId = await db.Connectors.Select(x => x.TechnicalConnectionId).SingleAsync();
            var roles = new List<TechnicalRole>();
            foreach (var name in new[] { "Z_P1", "Z_ROL", "Z_S2" })
            {
                var resource = name == "Z_ROL" ? await db.TechnicalAccessResources.SingleAsync(x => x.Id == old.TechnicalAccessResourceId)
                    : new TechnicalAccessResource { Code = name, BusinessApplicationId = old.BusinessApplicationId,
                        TechnicalConnectionId = connectionId, ExternalReference = name,
                        ExternalReferenceType = "SapRole", ResourceType = "PlatformRole" };
                if (resource.Id == 0) { db.Add(resource); await db.SaveChangesAsync(); }
                var role = new TechnicalRole { Code = name, Name = name, BusinessApplicationId = old.BusinessApplicationId,
                    ConnectorId = old.ConnectorId, TechnicalAccessResourceId = resource.Id, Action = "SapRoleProfile",
                    AccessMechanismId = old.AccessMechanismId, MaterializationMode = "PlatformEntitlement", DefaultTargetScope = "RoleOnly" };
                db.Add(role); roles.Add(role);
            }
            await db.SaveChangesAsync(); parentId = roles[0].Id; childId = roles[1].Id; siblingId = roles[2].Id;
            foreach (var child in roles.Skip(1)) db.Add(new TechnicalRoleComposition
                { ReceivingTechnicalRoleId = parentId, ContributingTechnicalRoleId = child.Id });
            var group = new MatrixGroup { Code = "SAP", Name = "SAP" }; db.Add(group); await db.SaveChangesAsync();
            var matrix = new SecurityMatrix { Code = "SAP", Name = "SAP directo", MatrixGroupId = group.Id, Status = "Published" };
            db.Add(matrix); await db.SaveChangesAsync(); matrixId = matrix.Id;
            var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = "Published" };
            db.Add(version); await db.SaveChangesAsync(); versionId = version.Id; matrix.PublishedVersionId = version.Id;
            db.Add(new SecurityMatrixRow { SecurityMatrixVersionId = versionId, RowNumber = 1, AccountId = seed.AccountId,
                PersonId = await db.Persons.Select(x => x.Id).SingleAsync(), TechnicalRoleId = parentId, ExpectedAccessType = "Required" });
            db.Add(new ApplicationConnectorAccountRecipient { PersonId = await db.Persons.Select(x => x.Id).SingleAsync(),
                AccountTechnicalConnectionId = await db.AccountTechnicalConnections.Select(x => x.Id).SingleAsync(),
                BusinessApplicationConnectorId = await db.BusinessApplicationConnectors.Select(x => x.Id).SingleAsync() });
            await db.SaveChangesAsync();
            foreach (var operation in new[] { "Grant", "Revoke", "Query", "Verify" })
                Assert.Equal(parentId, Assert.Single((await new TechnicalRoleGraphResolutionService(db)
                    .ResolveAsync([parentId], operation)).Targets).TargetId);
        }
        foreach (var directChild in new[] { false, true })
        {
            if (directChild)
            {
                scenario.Set("inheritancemodeldirect");
                if (authorizeChild)
                {
                    await using var policy = fixture.CreateContext();
                    policy.Add(new SecurityMatrixRow { SecurityMatrixVersionId = versionId, RowNumber = 2, AccountId = seed.AccountId,
                        PersonId = await policy.Persons.Select(x => x.Id).SingleAsync(), TechnicalRoleId = childId, ExpectedAccessType = "Required" });
                    await policy.SaveChangesAsync();
                }
            }
            await using (var captureDb = fixture.CreateContext()) await SapCapture(captureDb).CaptureAsync(seed.Connector, new(false, "Modelo físico SAP"));
            await using var db = fixture.CreateContext();
            var capture = await db.ConnectorRuns.OrderByDescending(x => x.Id).FirstAsync();
            var run = new AccessReconciliationRun { RunNumber = Guid.NewGuid().ToString("N"), Status = "Running" };
            db.Add(run); await db.SaveChangesAsync();
            await new AccessReconciliationEngine(db).ExecuteAsync(run, matrixId, versionId, capture.Id, default);
            var results = await db.AccessReconciliationResults.Where(x => x.AccessReconciliationRunId == run.Id).ToArrayAsync();
            Assert.Equal("Match", Assert.Single(results.Where(x => x.TechnicalRoleId == parentId)).ResultType);
            Assert.DoesNotContain(results, x => x.TechnicalRoleId == siblingId);
            if (directChild) Assert.Equal(authorizeChild ? "Match" : "UnauthorizedAccess",
                Assert.Single(results.Where(x => x.TechnicalRoleId == childId)).ResultType);
            else Assert.DoesNotContain(results, x => x.TechnicalRoleId == childId);
            var evaluated = new CertificationEvaluationEngine().Evaluate(await SapCertificationFactsAsync(db, capture), CertificationScope.All);
            Assert.Equal("Compliant", Assert.Single(evaluated.Where(x => x.AccessKind == "TechnicalRole" && x.AccessId == parentId)).AccessComparisonResult);
            Assert.DoesNotContain(evaluated, x => x.AccessKind == "TechnicalRole" && x.AccessId == siblingId);
            if (directChild) Assert.Equal(authorizeChild ? "Compliant" : "Excess",
                Assert.Single(evaluated.Where(x => x.AccessKind == "TechnicalRole" && x.AccessId == childId)).AccessComparisonResult);
            else Assert.DoesNotContain(evaluated, x => x.AccessKind == "TechnicalRole" && x.AccessId == childId);
            Assert.Equal(directChild && authorizeChild, await db.AccountTechnicalRoleAssignments.AnyAsync(x => x.TechnicalRoleId == childId && x.DesiredState == "Present"));
            Assert.False(await db.AccountTechnicalRoleAssignments.AnyAsync(x => x.TechnicalRoleId == siblingId && x.DesiredState == "Present"));
        }
    }
}
