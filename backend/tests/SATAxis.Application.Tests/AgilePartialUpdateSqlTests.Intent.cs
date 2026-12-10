using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    private static async Task AssertAlteredIntentAsync(PartialUpdateSqlFixture fixture, Seed seed, long taskId,
        bool alreadyApplied = false)
    {
        string payloadJson, afterJson, version, resultJson, operation;
        int auditCount, taskCount;
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            payloadJson = task.PayloadJson; resultJson = task.ResultJson; operation = task.OperationType;
            afterJson = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson;
            version = await VersionAsync(db, seed);
            auditCount = await db.AuditLogs.CountAsync(); taskCount = await db.ExecutionQueueItems.CountAsync();
        }
        for (var scenario = 0; scenario < 8; scenario++)
        {
            var payload = JsonNode.Parse(payloadJson)!;
            var after = JsonNode.Parse(afterJson)!.AsObject();
            switch (scenario)
            {
                case 0: payload["updateIntent"]!["ChangedProperties"] = new JsonArray(); break;
                case 1: after["IsDeleted"] = true; break;
                case 2:
                    // El código del Rol es inmutable; cada estructura también debe rechazar campos de otra entidad.
                    after[seed.Kind == "Role" ? "Code" : seed.Kind == "Squad" ? "Description" : "Objective"] = "Campo protegido";
                    break;
                case 3: after["InternalId"] = seed.Id + 1000; break;
                case 4: after.Remove("Name"); break;
                case 5: break; // Cambiar el tipo de operación no debe saltar los controles de la edición.
                case 6:
                case 7:
                    payload.AsObject().Remove("updateIntent");
                    payload.AsObject().Remove("baseRowVersion");
                    break;
            }
            var proposed = after.ToJsonString();
            payload["afterJson"] = proposed;
            await using (var db = fixture.CreateContext())
            {
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.PayloadJson = payload.ToJsonString();
                task.OperationType = scenario == 7 ? ExecutionOperationTypes.Delete
                    : scenario >= 5 ? ExecutionOperationTypes.Create : operation;
                (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = proposed;
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, proposed, taskId));
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(version, await VersionAsync(db, seed));
                Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
                Assert.Equal(taskCount, await db.ExecutionQueueItems.CountAsync());
                Assert.Equal(resultJson, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson);
                Assert.Equal(alreadyApplied, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt.HasValue);
                Assert.False((await EntityAsync(db, seed)).IsDeleted);
            }
        }
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            task.PayloadJson = payloadJson; task.OperationType = operation;
            (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = afterJson;
            await db.SaveChangesAsync();
        }
    }
}
