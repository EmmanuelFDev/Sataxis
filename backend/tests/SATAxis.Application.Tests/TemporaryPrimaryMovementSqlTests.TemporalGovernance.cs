using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AppliedMovementAndReturnUseTheirAuthorizedDatesAndOnlyTheirOwnDestinations(bool removeBoundRole)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var sourcePair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
        var targetPair = await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target);
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 4);
        var roles = Enumerable.Range(0, 4).Select(i => new LaborRole { Code = "CONT-ROL" + i, Name = "Rol " + i }).ToArray();
        db.AddRange(roles); await db.SaveChangesAsync();
        db.AddRange(new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = roles[0].Id },
            new PositionLaborRole { PositionId = targetPair.PositionId, LaborRoleId = roles[1].Id });
        for (var i = 0; i < roles.Length; i++) db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[i].Id, TechnicalPermissionId = permissions[i].Id });
        var bound = new PersonAdditionalLaborRoleAssignment { PersonId = source.PersonId, PersonOrganizationalAssignmentId = source.Id, LaborRoleId = roles[2].Id };
        db.AddRange(bound, new PersonAdditionalLaborRoleAssignment { PersonId = source.PersonId, LaborRoleId = roles[3].Id });
        var account = new Account { Username = "cuenta-retorno", PersonId = source.PersonId, TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id };
        db.Add(account); await db.SaveChangesAsync();
        var start = DateTimeOffset.UtcNow.AddSeconds(10); var end = start.AddSeconds(4);
        var response = await Service(db).MoveAsync(source.PublicId,
            new(seed.Target, start, true, end, Convert.ToBase64String(source.RowVersion), Reason: "Movimiento y retorno autorizados"));
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var rootId = await RunningAsync(db, ExecutionOperationTypes.Move);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyMovementByInternalIdAsync(source.Id, rootId)).Status);
        var parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == rootId); parent.Status = ExecutionQueueStatuses.Completed;
        parent.LockedByWorkerName = string.Empty; parent.LockedUntil = null;
        await db.SaveChangesAsync();
        var children = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == rootId).OrderBy(x => x.AvailableAt).ToArrayAsync();
        Assert.Equal(2, children.Length); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        var approver = new SysUser { Username = "aprobador-acceso", Email = "aprobador-acceso@example.invalid" };
        db.Add(approver); await db.SaveChangesAsync();
        db.Add(new AccessGovernancePolicy { Code = "ACCESOS", Name = "Aprobación técnica independiente", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new ApprovalLevelDefinition { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        async Task<int> Required(ExecutionQueueItem child, long permissionId, string operation) =>
            (await new AccessGovernancePolicyService(db).ResolveForHistoricalOriginAsync([], null, permissionId,
                operation, source.PersonId, child.Id, CancellationToken.None)).RequiredApprovalCount;
        foreach (var child in children)
        {
            child.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            var returning = child.Id == children[1].Id;
            var grant = permissions[returning ? 0 : 1].Id; var revoke = permissions[returning ? 1 : 0].Id;
            Assert.Equal(1, await Required(child, grant, TechnicalPermissionOperationTypes.Grant));
            var wait = child.AvailableAt - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait + TimeSpan.FromMilliseconds(20));
            Assert.Equal(1, await Required(child, grant, TechnicalPermissionOperationTypes.Grant));
            Assert.Equal(1, await Required(child, revoke, TechnicalPermissionOperationTypes.Revoke));
            Assert.Equal(1, await Required(child, permissions[3].Id, TechnicalPermissionOperationTypes.Grant));
            var scope = PolicyAccessReconciliationCheckpoint.Read(child.ResultJson)!.PersonScopes[source.PersonId];
            Assert.DoesNotContain(permissions[3].Id, scope.TechnicalPermissionIds);
            var connection = await db.TechnicalConnections.SingleAsync(); connection.ConfigurationJson = "{\"host\":\"corregido\",\"port\":389}";
            await db.SaveChangesAsync(); Assert.Equal(1, await Required(child, grant, TechnicalPermissionOperationTypes.Grant));
            if (!returning && removeBoundRole) { bound.IsDeleted = true; await db.SaveChangesAsync(); }
            if (returning)
            {
                var effective = (await new EffectiveAccessCalculationService(db).CalculateAsync(source.PersonId, child.AvailableAt))!;
                Assert.Equal(!removeBoundRole, effective.Permissions.Any(x => x.AccessId == permissions[2].Id && x.Expected));
                Assert.Contains(effective.Permissions, x => x.AccessId == permissions[0].Id && x.Expected);
            }
            child.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        Assert.Equal(0, await new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow));
        Assert.Equal(3, await db.ExecutionQueueItems.CountAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }
}
