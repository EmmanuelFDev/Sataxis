using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapCompositeChildCanBeGrantedDirectlyWithoutChangingItsInheritedAccess(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        SapRoleAssignment[] inherited = [new() { RoleName = "Z_P1", ValidFrom = "20000101", ValidTo = "99991231" },
            new() { RoleName = "Z_S1", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "C" },
            new() { RoleName = "Z_S2", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "C" }];
        target.SetRoles(inherited);
        var seed = await ConfigureSapTaskAsync(fixture, target, role, "sapwritepfcg");
        await using var db = fixture.CreateContext();
        (await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO")).ExternalReference = "Z_S1";
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "hijo-directo", "Asignación directa independiente del compuesto");
        var state = new TechnicalAccessAssignmentStateService(db);
        if (role) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
        else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
        task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
        task.RecommendedAction = "Grant"; task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(new[] { source });
        if (!role) db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "InheritConnector" });
        await db.SaveChangesAsync();
        var granted = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(granted); Assert.True(granted.Status == "Verified", granted.ErrorMessage);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(inherited, target.Roles.Where(x => x.RoleName != "Z_S1" || x.OriginFlag == "C").ToArray()));
        var direct = Assert.Single(target.Roles.Where(x => x.RoleName == "Z_S1" && x.OriginFlag == ""));
        Assert.Equal(DateTime.Now.ToString("yyyyMMdd"), direct.ValidFrom); Assert.Equal("99991231", direct.ValidTo);
        Assert.Equal("Present", await ObservedAsync(db, seed)); Assert.Equal(1, target.Attempts);
        var verification = await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == seed.TaskId && x.Operation == "Grant")
            .OrderByDescending(x => x.Id).FirstAsync();
        using var wrapper = JsonDocument.Parse(verification.ResultJson);
        using var observation = JsonDocument.Parse(wrapper.RootElement.GetProperty("StructuredOutputJson").GetString()!);
        Assert.True(observation.RootElement.GetProperty("permissionPresent").GetBoolean());
        Assert.True(observation.RootElement.GetProperty("hasInheritedAccess").GetBoolean());
        var repeated = await AddSapTaskAsync(db, seed, "Grant");
        var repeatedResult = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(repeated.TaskId, Request(repeated));
        Assert.NotNull(repeatedResult); Assert.True(repeatedResult.Status == "Verified", repeatedResult.ErrorMessage);
        Assert.Equal(1, target.Attempts); Assert.Equal(4, target.Roles.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapCompositeDirectChildRevokePreservesParentAndEffectiveInheritedAccess(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        SapRoleAssignment[] inherited = [new() { RoleName = "Z_P1", ValidFrom = "20000101", ValidTo = "99991231" },
            new() { RoleName = "Z_S1", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "C" },
            new() { RoleName = "Z_S2", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "C" }];
        target.SetRoles([.. inherited, new() { RoleName = "Z_S1", ValidFrom = "20050101", ValidTo = "20991231" }]);
        var seed = await ConfigureSapTaskAsync(fixture, target, role, "sapwritepfcg");
        await using var db = fixture.CreateContext();
        (await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO")).ExternalReference = "Z_S1";
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var deviation = new AccessDeviation { DeviationNumber = "SAP-DIRECTO", DeviationType = "UnauthorizedAccess",
            AccountId = seed.AccountId, PersonId = task.PersonId, BusinessApplicationId = task.BusinessApplicationId,
            TechnicalPlatformId = task.TechnicalPlatformId, ConnectorId = task.ConnectorId,
            TechnicalRoleId = task.TechnicalRoleId, TechnicalPermissionId = task.TechnicalPermissionId,
            Description = "Asignación directa no requerida; herencia informativa conservada." };
        db.Add(deviation); await db.SaveChangesAsync(); task.AccessDeviationId = deviation.Id;
        await db.SaveChangesAsync();
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result); Assert.True(result.Status == "Verified", result.ErrorMessage);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(inherited, target.Roles));
        Assert.Equal(1, target.Attempts);
        var verification = await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == seed.TaskId && x.Operation == "Revoke")
            .OrderByDescending(x => x.Id).FirstAsync();
        Assert.Contains("acceso sigue presente", verification.ResultJson);
        using var wrapper = JsonDocument.Parse(verification.ResultJson);
        using var observation = JsonDocument.Parse(wrapper.RootElement.GetProperty("StructuredOutputJson").GetString()!);
        Assert.False(observation.RootElement.GetProperty("permissionPresent").GetBoolean());
        Assert.True(observation.RootElement.GetProperty("effectiveAccessPresent").GetBoolean());
        Assert.False(observation.RootElement.GetProperty("directAssignmentPresent").GetBoolean());
        Assert.True(observation.RootElement.GetProperty("hasInheritedAccess").GetBoolean());
        Assert.Equal("Remediated", (await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id)).Status);
        var repeated = await AddSapTaskAsync(db, seed, "Revoke");
        var repeatedResult = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(repeated.TaskId, Request(repeated));
        Assert.NotNull(repeatedResult); Assert.True(repeatedResult.Status == "Verified", repeatedResult.ErrorMessage);
        Assert.Equal(1, target.Attempts);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(inherited, target.Roles));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapCompositeGovernedGrantAndRevokeVerifyParentWithoutCreatingExpectedChildren(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); target.SetRoles([]);
        var seed = await ConfigureSapTaskAsync(fixture, target, role, "sapwritepfcg");
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var resource = await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO");
        resource.ExternalReference = "Z_P1";
        if (role)
        {
            var parent = await db.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId);
            foreach (var name in new[] { "Z_S1", "Z_S2" })
            {
                var childResource = new TechnicalAccessResource { Code = name, ExternalReference = name,
                    ExternalReferenceType = "SapRole", ResourceType = "PlatformRole",
                    BusinessApplicationId = resource.BusinessApplicationId, TechnicalConnectionId = resource.TechnicalConnectionId };
                db.Add(childResource); await db.SaveChangesAsync();
                var child = new TechnicalRole { Code = name, Name = name, BusinessApplicationId = parent.BusinessApplicationId,
                    ConnectorId = parent.ConnectorId, Action = "SapRoleProfile", AccessMechanismId = parent.AccessMechanismId,
                    TechnicalAccessResourceId = childResource.Id, MaterializationMode = "PlatformEntitlement", DefaultTargetScope = "RoleOnly" };
                db.Add(child); await db.SaveChangesAsync();
                db.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = child.Id });
            }
            await db.SaveChangesAsync();
            foreach (var operation in new[] { "Grant", "Revoke", "Query", "Verify" })
                Assert.Equal(parent.Id, Assert.Single((await new TechnicalRoleGraphResolutionService(db).ResolveAsync([parent.Id], operation)).Targets).TargetId);
        }
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "sap-compuesto", "Compuesto de prueba autorizado");
        var state = new TechnicalAccessAssignmentStateService(db);
        if (role) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
        else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
        task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
        task.RecommendedAction = "Grant"; task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(new[] { source });
        if (!role) db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "InheritConnector" });
        await db.SaveChangesAsync();
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result); Assert.True(result.Status == "Verified", result.ErrorMessage);
        Assert.Equal(3, target.Roles.Length); Assert.Equal(2, target.Roles.Count(row => row.OriginFlag == "C"));
        Assert.Equal("Present", await ObservedAsync(db, seed));
        Assert.Equal(role ? 2 : 0, await db.TechnicalAccessResources.CountAsync(x => x.ExternalReference == "Z_S1" || x.ExternalReference == "Z_S2"));
        Assert.False(await db.AccountTechnicalRoleAssignments.AnyAsync(x => x.AccountId == seed.AccountId && x.TechnicalRoleId != seed.AccessId));
        db.ChangeTracker.Clear();
        if (role) await state.CloseRoleJustificationAsync(seed.AccountId, seed.AccessId, [source], "Retiro autorizado");
        else await state.ClosePermissionJustificationAsync(seed.AccountId, seed.AccessId, [source], "Retiro autorizado");
        var revoke = await AddSapTaskAsync(db, seed, "Revoke");
        var removed = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(revoke.TaskId, Request(revoke));
        Assert.NotNull(removed); Assert.True(removed.Status == "Verified", removed.ErrorMessage);
        Assert.Empty(target.Roles); Assert.Equal(2, target.Attempts);
        Assert.Equal("Absent", await ObservedAsync(db, seed));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SapCompositeRevokeKeepsIndependentChildAuthorizationAndDirectAssignment(bool childIsRole, bool childDirectPresent)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        target.SetRoles([new() { RoleName = "Z_P1", ValidFrom = "20000101", ValidTo = "99991231" },
            new() { RoleName = "Z_S1", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "C" },
            new() { RoleName = "Z_S2", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "C" }]);
        SapRoleAssignment[] independent = childDirectPresent
            ? [new() { RoleName = "Z_S1", ValidFrom = "20050101", ValidTo = "20991231" }] : [];
        target.SetRoles([.. target.Roles, .. independent]);
        var seed = await ConfigureSapTaskAsync(fixture, target, true, "sapwritepfcg");
        await using var db = fixture.CreateContext();
        var parent = await db.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId);
        var resource = await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO"); resource.ExternalReference = "Z_P1";
        var childResource = new TechnicalAccessResource { Code = "SAP-HIJO", ResourceType = "PlatformRole", ExternalReferenceType = "SapRole",
            ExternalReference = "Z_S1", BusinessApplicationId = resource.BusinessApplicationId, TechnicalConnectionId = resource.TechnicalConnectionId };
        db.Add(childResource); await db.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(db);
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "otro-origen-hijo", "Hijo todavía necesario");
        long childId;
        if (childIsRole)
        {
            var child = new TechnicalRole { Code = "SAP-HIJO", Name = "Hijo", Action = "SapRoleProfile", MaterializationMode = "PlatformEntitlement",
                DefaultTargetScope = "RoleOnly", AccessMechanismId = parent.AccessMechanismId,
                ConnectorId = parent.ConnectorId, BusinessApplicationId = parent.BusinessApplicationId, TechnicalAccessResourceId = childResource.Id };
            db.Add(child); await db.SaveChangesAsync();
            childId = child.Id;
            db.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = child.Id });
            await db.SaveChangesAsync();
            await state.SynchronizeRoleJustificationsAsync(seed.AccountId, null, child.Id, [source], "Prueba");
        }
        else
        {
            var child = new TechnicalPermission { Code = "SAP-HIJO", Name = "Hijo", Action = "SapRoleProfile", ConnectorId = parent.ConnectorId!.Value,
                BusinessApplicationId = parent.BusinessApplicationId!.Value, TechnicalAccessResourceId = childResource.Id };
            db.Add(child); await db.SaveChangesAsync();
            childId = child.Id;
            await state.SynchronizePermissionJustificationsAsync(seed.AccountId, null, child.Id, [source], "Prueba");
        }
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result); Assert.True(result.Status == "Verified", result.ErrorMessage);
        Assert.Equal(1, target.Attempts);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(independent, target.Roles));
        Assert.Equal("Absent", await ObservedAsync(db, seed));
        var childDesired = childIsRole
            ? await db.AccountTechnicalRoleAssignments.Where(x => x.AccountId == seed.AccountId && x.TechnicalRoleId == childId).Select(x => x.DesiredState).SingleAsync()
            : await db.AccountTechnicalPermissionAssignments.Where(x => x.AccountId == seed.AccountId && x.TechnicalPermissionId == childId).Select(x => x.DesiredState).SingleAsync();
        Assert.Equal("Present", childDesired);
        Assert.False(await db.PlatformAccessChangeEvidence.AnyAsync(x => x.AccessRemediationTaskId == seed.TaskId
            && (childIsRole ? x.TechnicalRoleId == childId : x.TechnicalPermissionId == childId)));
    }
}
