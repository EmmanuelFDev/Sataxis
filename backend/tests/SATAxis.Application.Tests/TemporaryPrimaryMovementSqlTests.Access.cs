using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementAndReturnKeepSecondaryPermissionsAndDoNotReviveRemovedAdditionalRoles()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var from = DateTimeOffset.UtcNow.AddHours(2);
        var to = from.AddHours(3).AddSeconds(19);
        long[] permissionIds;
        long personId;
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            personId = source.PersonId;
            var sourcePair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
            var targetPair = await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target);
            var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 6);
            permissionIds = permissions.Select(x => x.Id).ToArray();
            var roles = Enumerable.Range(0, 4).Select(i => new LaborRole { Code = $"TEMP-L{i}", Name = $"Rol {i}" }).ToArray();
            var secondaryPosition = new Position { Code = "TEMP-SECONDARY", Name = "Secundaria" };
            db.AddRange(roles); db.Add(secondaryPosition);
            await db.SaveChangesAsync();
            var secondaryPair = new OrganizationUnitPosition { OrganizationUnitId = sourcePair.OrganizationUnitId, PositionId = secondaryPosition.Id };
            db.AddRange(secondaryPair,
                new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = roles[0].Id },
                new PositionLaborRole { PositionId = targetPair.PositionId, LaborRoleId = roles[1].Id },
                new PositionLaborRole { PositionId = secondaryPosition.Id, LaborRoleId = roles[2].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[0].Id, TechnicalPermissionId = permissionIds[0] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[0].Id, TechnicalPermissionId = permissionIds[2] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[1].Id, TechnicalPermissionId = permissionIds[1] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[2].Id, TechnicalPermissionId = permissionIds[2] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[2].Id, TechnicalPermissionId = permissionIds[3] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[3].Id, TechnicalPermissionId = permissionIds[4] });
            await db.SaveChangesAsync();
            db.AddRange(new PersonOrganizationalAssignment { PersonId = personId, OrganizationUnitPositionId = secondaryPair.Id, ValidFrom = from.AddDays(-1) },
                new PersonAdditionalLaborRoleAssignment { PersonId = personId, PersonOrganizationalAssignmentId = source.Id, LaborRoleId = roles[3].Id });
            await db.SaveChangesAsync();
            var response = await Service(db).MoveAsync(source.PublicId, new(seed.Target, from, true, to, Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"));
            Assert.True(response.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(response.Value));
            var queueId = await RunningAsync(db, ExecutionOperationTypes.Move);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            async Task<long[]> Expected(DateTimeOffset instant) => (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, instant))!
                .Permissions.Where(x => x.Expected).Select(x => x.AccessId).Order().ToArray();
            Assert.Equal(new[] { permissionIds[0], permissionIds[2], permissionIds[3], permissionIds[4] }.Order(), await Expected(from.AddTicks(-1)));
            Assert.Equal(new[] { permissionIds[1], permissionIds[2], permissionIds[3] }.Order(), await Expected(from));
            Assert.Equal(new[] { permissionIds[0], permissionIds[2], permissionIds[3], permissionIds[4] }.Order(), await Expected(to));
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            var transitions = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == movement.PreparationQueueItemId).ToArrayAsync();
            Assert.Equal(2, transitions.Length);
            foreach (var transition in transitions)
            {
                var scope = PolicyAccessReconciliationCheckpoint.Read(transition.ResultJson)!.PersonScopes[personId];
                Assert.True(scope.ReconcileAccountSelection);
                Assert.DoesNotContain(permissionIds[3], scope.TechnicalPermissionIds);
                Assert.DoesNotContain(permissionIds[5], scope.TechnicalPermissionIds);
            }
            (await db.PersonAdditionalLaborRoleAssignments.SingleAsync()).ValidTo = to.AddSeconds(-1);
            await db.SaveChangesAsync();
            Assert.Equal(new[] { permissionIds[0], permissionIds[2], permissionIds[3] }.Order(), await Expected(to));
            // Un origen inactivo no recupera permisos. El destino igualmente vence en el instante solicitado.
            var source = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.SourceAssignmentId);
            var pair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
            (await db.Positions.SingleAsync(x => x.Id == pair.PositionId)).Status = "Inactive";
            await db.SaveChangesAsync();
            Assert.Equal(new[] { permissionIds[2], permissionIds[3] }.Order(), await Expected(to));
        }
    }
}
