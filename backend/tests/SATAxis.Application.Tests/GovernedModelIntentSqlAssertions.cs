using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

internal static class GovernedModelIntentSqlAssertions
{
    public static async Task RejectAlteredTaskAsync(PartialUpdateSqlFixture fixture, long taskId,
        Func<SataxisDbContext, string, Task> apply, Func<SataxisDbContext, Task<byte[]>> currentVersion,
        bool hasModelDefinition = false, bool alreadyApplied = false)
    {
        string originalPayload, afterJson;
        byte[] version;
        int auditCount, taskCount;
        await using (var db = fixture.CreateContext())
        {
            originalPayload = (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson;
            afterJson = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson;
            version = await currentVersion(db);
            auditCount = await db.AuditLogs.CountAsync();
            taskCount = await db.ExecutionQueueItems.CountAsync();
        }
        for (var scenario = 0; scenario < (hasModelDefinition ? 9 : 8); scenario++)
        {
            var payload = JsonNode.Parse(originalPayload)!.AsObject();
            switch (scenario)
            {
                case 0: payload.Remove("baseRowVersion"); break;
                case 1: payload.Remove("updateIntent"); break;
                case 2: payload["updateIntent"]!["RequestedProperties"] = new JsonArray("isDeleted"); break;
                case 3: payload["updateIntent"]!["ChangedProperties"] = new JsonArray(); break;
                case 4:
                    var first = payload["updateIntent"]!["RequestedProperties"]![0]!.GetValue<string>();
                    payload["updateIntent"]!["RequestedProperties"] = new JsonArray(first, first); break;
                case 5: payload["beforeJson"] = "{}"; break;
                case 6: payload["afterJson"] = "{}"; break;
                case 7: payload["baseRowVersion"] = "AQID"; break;
                case 8:
                    var definition = JsonNode.Parse(payload["modelDefinitionJson"]!.GetValue<string>())!;
                    definition["Name"] = "Definición ajena a la propuesta";
                    payload["modelDefinitionJson"] = definition.ToJsonString(); break;
            }
            await using (var db = fixture.CreateContext())
            {
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson = payload.ToJsonString();
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => apply(db, afterJson));
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(version, await currentVersion(db));
                Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
                Assert.Equal(taskCount, await db.ExecutionQueueItems.CountAsync());
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId);
                Assert.Equal(alreadyApplied, snapshot.AppliedAt.HasValue);
                Assert.Equal(afterJson, snapshot.AfterJson);
            }
        }
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson = originalPayload;
            await db.SaveChangesAsync();
        }
    }
}
