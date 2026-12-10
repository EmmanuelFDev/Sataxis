using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryAgileModelAppliesGovernedDeactivationAndActivationAsVersionedUpdates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);

        foreach (var seed in seeds.OrderBy(value => value.Kind == "Tribe" ? 1 : 0))
            await AssertStatusTransitionAsync(fixture, seed, "Inactivo", ExecutionOperationTypes.Deactivate,
                rejectOppositeOperation: seed.Kind == "Squad");

        foreach (var seed in seeds)
            await AssertStatusTransitionAsync(fixture, seed, "Activo", ExecutionOperationTypes.Activate);
    }

    private static async Task AssertStatusTransitionAsync(
        PartialUpdateSqlFixture fixture,
        Seed seed,
        string requestedStatus,
        string expectedOperation,
        bool rejectOppositeOperation = false)
    {
        long taskId;
        string afterJson;

        await using (var db = fixture.CreateContext())
        {
            var service = Service(db);
            if (seed.Kind == "Role")
            {
                var role = await db.AgileRoles.SingleAsync(value => value.Id == seed.Id);
                await service.SaveRoleModelAsync(seed.PublicId, new SaveAgileRoleModelRequest(
                    role.Code,
                    role.Name,
                    role.Description,
                    requestedStatus,
                    role.ValidFrom,
                    role.ValidTo,
                    $"Prueba de {expectedOperation} para {seed.Kind}")
                {
                    RowVersion = Convert.ToBase64String(role.RowVersion)
                });
            }
            else
            {
                var current = await service.GetStructureAsync(seed.Kind, seed.PublicId)
                    ?? throw new InvalidOperationException("No se encontró la estructura Agile de prueba.");
                await service.SaveStructureAsync(seed.Kind, seed.PublicId,
                    AgileStructureUpdateContract.FromModel(current) with
                    {
                        Status = requestedStatus,
                        Reason = $"Prueba de {expectedOperation} para {seed.Kind}"
                    });
            }

            var task = await db.ExecutionQueueItems
                .Where(value => value.EntityType == "Agile" + seed.Kind && value.EntityId == seed.Id)
                .OrderByDescending(value => value.Id)
                .FirstAsync();
            Assert.Equal(expectedOperation, task.OperationType);
            taskId = task.Id;
            afterJson = await db.AccessChangeEntitySnapshots
                .Where(value => value.ExecutionQueueItemId == taskId)
                .Select(value => value.AfterJson)
                .SingleAsync();
            task.Status = ExecutionQueueStatuses.Running;
            if (rejectOppositeOperation)
                task.OperationType = expectedOperation == ExecutionOperationTypes.Activate
                    ? ExecutionOperationTypes.Deactivate
                    : ExecutionOperationTypes.Activate;
            await db.SaveChangesAsync();
        }

        if (rejectOppositeOperation)
        {
            await using var mismatchedDb = fixture.CreateContext();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => ApplyAsync(mismatchedDb, seed, afterJson, taskId));
            Assert.Contains("no cambia el estado", error.Message, StringComparison.OrdinalIgnoreCase);
            mismatchedDb.ChangeTracker.Clear();
            var task = await mismatchedDb.ExecutionQueueItems.SingleAsync(value => value.Id == taskId);
            task.OperationType = expectedOperation;
            await mismatchedDb.SaveChangesAsync();
        }

        await using (var applyDb = fixture.CreateContext())
            await ApplyAsync(applyDb, seed, afterJson, taskId);

        await using (var verifyDb = fixture.CreateContext())
        {
            var entity = await EntityAsync(verifyDb, seed);
            Assert.Equal(requestedStatus, ReadEntityStatus(entity));
            Assert.NotNull((await verifyDb.AccessChangeEntitySnapshots
                .SingleAsync(value => value.ExecutionQueueItemId == taskId)).AppliedAt);
            (await verifyDb.ExecutionQueueItems.SingleAsync(value => value.Id == taskId)).Status = ExecutionQueueStatuses.Completed;
            await verifyDb.SaveChangesAsync();
        }
    }

    private static string ReadEntityStatus(PublicEntity entity) => entity switch
    {
        AgileTribe value => value.Status,
        AgileSquad value => value.Status,
        AgileChapter value => value.Status,
        AgileGuild value => value.Status,
        AgileRole value => value.Status,
        _ => throw new InvalidOperationException("El tipo de entidad Agile no es válido.")
    };
}
