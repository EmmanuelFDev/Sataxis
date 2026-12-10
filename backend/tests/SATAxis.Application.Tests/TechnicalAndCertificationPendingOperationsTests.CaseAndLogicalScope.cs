using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalAndCertificationPendingOperationsTests
{
    [Fact]
    public async Task ManualDecisionIsSharedOnlyByDetectionsOfItsCase()
    {
        await using var db = Database();
        await VerifyCaseDecision(db);
    }

    [Fact]
    public async Task LogicalCompositionShowsOnlyChangedApplicationScopesWithoutManagementActions()
    {
        await using var db = Database();
        await VerifyLogicalApplications(db);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCaseDecisionAndLogicalCompositionKeepExactAdministrativeScopes()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await VerifyCaseDecision(db);
        await VerifyLogicalApplications(db);
    }

    private static async Task VerifyCaseDecision(SataxisDbContext db)
    {
        var data = await Seed(db, "CASE-SHARED");
        var detections = Enumerable.Range(0, 8).Select(index => new AccessDeviation {
            DeviationNumber = "CASE-" + index, DeviationType = "Excess", PersonId = data.Person.Id,
            AccountId = data.Account.Id, BusinessApplicationId = data.Application.Id, ConnectorId = data.Connector.Id,
            TechnicalPlatformId = data.Platform.Id, TechnicalRoleId = data.Role.Id }).ToArray();
        var foreign = new AccessDeviation { DeviationNumber = "CASE-FOREIGN", DeviationType = "Excess",
            PersonId = data.Person.Id, AccountId = data.Account.Id, BusinessApplicationId = data.OtherApplication.Id,
            ConnectorId = data.Connector.Id, TechnicalPlatformId = data.Platform.Id, TechnicalRoleId = data.Role.Id };
        db.AddRange(detections); db.Add(foreign); await db.SaveChangesAsync();
        Assert.Single(detections.Select(item => item.AccessDeviationCaseId).Distinct());
        Assert.NotNull(detections[0].AccessDeviationCaseId);
        Assert.NotEqual(detections[0].AccessDeviationCaseId, foreign.AccessDeviationCaseId);
        foreach (var operation in new[] { ExecutionOperationTypes.MarkFalsePositive, ExecutionOperationTypes.AcceptRisk,
            ExecutionOperationTypes.Grant, ExecutionOperationTypes.Revoke })
        {
            var task = await Queue(db, detections[0], ExecutionQueueTypes.OperationalCatalogLifecycle);
            task.OperationType = operation;
            task.PayloadJson = "{\"operationVariant\":\"ManualBusinessAction\"}";
            await db.SaveChangesAsync();
            foreach (var detection in detections)
            {
                var state = Assert.Single(await States(db, detection));
                var visible = Assert.Single(state.PendingOperations);
                Assert.Equal(task.PublicId, visible.TaskId);
                Assert.Equal(detections[0].PublicId, visible.EntityId);
                Assert.True(visible.CanManageFromContext);
                if (detection != detections[0]) Assert.Empty(state.GovernedOperations);
            }
            Assert.Empty(await States(db, foreign));
            if (operation == ExecutionOperationTypes.Revoke)
            {
                task.Status = ExecutionQueueStatuses.Completed; task.ResultJson = "{\"applied\":true}";
                var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                    EntityType = nameof(Person), EntityId = data.Person.Id, ParentExecutionQueueItemId = task.Id,
                    Status = ExecutionQueueStatuses.Running };
                db.Add(child); await db.SaveChangesAsync();
                foreach (var detection in detections)
                {
                    var pending = Assert.Single(Assert.Single(await States(db, detection)).PendingOperations);
                    Assert.Equal(task.PublicId, pending.TaskId); Assert.Equal(1, pending.ChildSummary.Active);
                }
                child.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
            }
            task.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
            foreach (var detection in detections) Assert.Empty(await States(db, detection));
        }
        var unrelated = await Queue(db, detections[0], ExecutionQueueTypes.OperationalCatalogLifecycle);
        unrelated.OperationType = ExecutionOperationTypes.UpdateAttributes; await db.SaveChangesAsync();
        Assert.Empty(await States(db, detections[1]));
    }

    private static async Task VerifyLogicalApplications(SataxisDbContext db)
    {
        var data = await Seed(db, "LOGICAL-SCOPE");
        var logical = new TechnicalRole { Code = "LOGICAL-ROOT", Name = "Contenedor lógico" };
        var nested = new TechnicalRole { Code = "LOGICAL-NESTED", Name = "Contenedor anidado" };
        var foreignResource = new TechnicalAccessResource { Code = "FOREIGN-RESOURCE", TechnicalConnectionId = data.Connection.Id,
            BusinessApplicationId = data.OtherApplication.Id, ExternalReference = "foreign", ExternalReferenceType = "Text" };
        db.Add(foreignResource); await db.SaveChangesAsync();
        var foreignPermission = new TechnicalPermission { Code = "FOREIGN-PERM", Name = "Permiso ajeno",
            BusinessApplicationId = data.OtherApplication.Id, ConnectorId = data.Connector.Id,
            TechnicalAccessResourceId = foreignResource.Id, Action = "Read" };
        db.AddRange(logical, nested, foreignPermission); await db.SaveChangesAsync();
        db.Add(new TechnicalRolePermission { TechnicalRoleId = nested.Id, TechnicalPermissionId = data.Permission.Id });
        await db.SaveChangesAsync();
        var unchanged = new { TechnicalPermissionIds = new[] { foreignPermission.Id } };
        var rename = await Proposal(db, logical, unchanged, unchanged);
        Assert.Empty(await States(db, data.OtherApplication));
        var addition = await Proposal(db, logical, new { TechnicalPermissionIds = new[] { foreignPermission.Id }, RoleRelations = Array.Empty<object>() },
            new { TechnicalPermissionIds = new[] { foreignPermission.Id }, RoleRelations = new[] { new { ContributingTechnicalRoleId = nested.Id } } });
        var visible = Assert.Single(Assert.Single(await States(db, data.Application)).PendingOperations);
        Assert.Equal(addition.PublicId, visible.TaskId); Assert.False(visible.CanManageFromContext);
        Assert.Empty(await States(db, data.OtherApplication));
        Assert.DoesNotContain(Assert.Single(await States(db, logical)).PendingOperations, item => item.TaskId == rename.PublicId && !item.CanManageFromContext);
        addition.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        Assert.Empty(await States(db, data.Application));
        // Retirar el último Permiso también debe ser visible antes de materializar la nueva composición.
        var removal = await Proposal(db, logical, new { TechnicalPermissionIds = new[] { data.Permission.Id } },
            new { TechnicalPermissionIds = Array.Empty<long>() });
        visible = Assert.Single(Assert.Single(await States(db, data.Application)).PendingOperations);
        Assert.Equal(removal.PublicId, visible.TaskId); Assert.False(visible.CanManageFromContext);
        Assert.Empty(await States(db, data.OtherApplication));
        removal.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        var joint = await Proposal(db, logical, new { TechnicalPermissionIds = Array.Empty<long>() },
            new { TechnicalPermissionIds = new[] { data.Permission.Id, foreignPermission.Id } });
        foreach (var application in new[] { data.Application, data.OtherApplication })
        {
            visible = Assert.Single(Assert.Single(await States(db, application)).PendingOperations);
            Assert.Equal(joint.PublicId, visible.TaskId); Assert.False(visible.CanManageFromContext);
        }
    }
}
