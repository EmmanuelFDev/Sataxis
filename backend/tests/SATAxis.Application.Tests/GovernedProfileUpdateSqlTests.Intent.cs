using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class GovernedProfileUpdateSqlTests
{
    private static async Task VerifyIntentApplicationAsync(DbContextOptions<SataxisDbContext> options, long taskId,
        byte[] version, string[] requested, string[] changed)
    {
        string originalPayload, originalAfter, entityType;
        long entityId;
        int auditCount, taskCount;
        await using (var db = new SataxisDbContext(options))
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            entityType = task.EntityType; entityId = Assert.IsType<long>(task.EntityId);
            originalPayload = task.PayloadJson;
            originalAfter = (await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson;
            var payload = JsonNode.Parse(originalPayload)!;
            Assert.Equal(Convert.ToBase64String(version), payload["baseRowVersion"]!.GetValue<string>());
            AssertIntent(payload["updateIntent"]!, requested, changed);
            if (entityType == nameof(Person)) AssertIntent(JsonNode.Parse(originalAfter)!["UpdateIntent"]!, requested, changed);
            auditCount = await db.AuditLogs.CountAsync(); taskCount = await db.ExecutionQueueItems.CountAsync();
        }

        // Cada corrupción se persiste en la base aislada y se ejecuta con un contexto nuevo.
        for (var scenario = 0; scenario < (entityType == nameof(Person) ? 9 : 8); scenario++)
        {
            var payload = JsonNode.Parse(originalPayload)!.AsObject();
            var after = JsonNode.Parse(originalAfter)!.AsObject();
            var intent = (entityType == nameof(Person) ? after["UpdateIntent"]! : payload["updateIntent"]!).AsObject();
            switch (scenario)
            {
                case 0: payload.Remove("updateIntent"); break;
                case 1: payload["baseRowVersion"] = "AQIDBAUGBwg="; break;
                case 2: intent["ChangedProperties"] = new JsonArray(); break;
                case 3:
                    intent["ChangedProperties"] = new JsonArray();
                    payload["updateIntent"] = intent.DeepClone(); break;
                case 4:
                    intent["RequestedProperties"] = new JsonArray("isDeleted");
                    payload["updateIntent"] = intent.DeepClone(); break;
                case 5:
                    intent["RequestedProperties"] = new JsonArray(requested[0], requested[0]);
                    payload["updateIntent"] = intent.DeepClone(); break;
                case 6: payload.Remove("baseRowVersion"); break;
                case 7:
                    after.Remove("Contract"); after.Remove("UpdateIntent");
                    payload.Remove("updateIntent"); payload.Remove("baseRowVersion"); break;
            }
            var afterJson = scenario == 8 ? string.Empty : after.ToJsonString();
            payload["afterJson"] = afterJson;
            await using (var db = new SataxisDbContext(options))
            {
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson = payload.ToJsonString();
                (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = afterJson;
                await db.SaveChangesAsync();
            }
            await using (var db = new SataxisDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(db, afterJson));
            await VerifyUnchanged();
        }

        await using (var db = new SataxisDbContext(options))
        {
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson = originalPayload;
            (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = originalAfter;
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(db, originalAfter, failAudit: true));
        await VerifyUnchanged();
        await using (var db = new SataxisDbContext(options)) await Apply(db, originalAfter);
        byte[] laterVersion;
        await using (var db = new SataxisDbContext(options))
        {
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            Assert.Equal(auditCount + 1, await db.AuditLogs.CountAsync());
            var audit = await db.AuditLogs.OrderByDescending(x => x.Id).FirstAsync();
            var values = JsonNode.Parse(audit.NewValuesJson)!;
            var profile = entityType == nameof(Person) ? values["Proposal"]! : values;
            AssertIntent(profile["UpdateIntent"]!, requested, changed);
            Assert.Equal(Convert.ToBase64String(version), profile["RowVersion"]!.GetValue<string>());
            if (entityType == nameof(Person))
                (await db.Persons.SingleAsync(x => x.Id == entityId)).Notes = "Edición posterior que debe conservarse";
            else
                (await db.OrganizationUnits.SingleAsync(x => x.Id == entityId)).Description = "Edición posterior que debe conservarse";
            await db.SaveChangesAsync();
            laterVersion = await CurrentVersion(db);
        }
        await using (var db = new SataxisDbContext(options)) await Apply(db, originalAfter);
        await using (var db = new SataxisDbContext(options))
        {
            Assert.Equal(laterVersion, await CurrentVersion(db));
            Assert.Equal(auditCount + 1, await db.AuditLogs.CountAsync());
            Assert.Equal(taskCount, await db.ExecutionQueueItems.CountAsync());
            Assert.Equal(originalPayload, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson);
        }

        async Task Apply(SataxisDbContext db, string afterJson, bool failAudit = false)
        {
            if (entityType == nameof(Person))
                await Impact(db, failAudit ? new FailingAudit() : null).ApplyPersonAgileLifecycleByInternalIdAsync(entityId, "Deactivate", taskId);
            else
                Assert.Empty(await UnitService(db, failAudit ? new FailingAudit() : null).ApplyModelByInternalTaskIdAsync(taskId));
        }
        async Task VerifyUnchanged()
        {
            await using var db = new SataxisDbContext(options);
            Assert.Equal(version, await CurrentVersion(db));
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
            Assert.Equal(taskCount, await db.ExecutionQueueItems.CountAsync());
        }
        Task<byte[]> CurrentVersion(SataxisDbContext db) => entityType == nameof(Person)
            ? db.Persons.AsNoTracking().Where(x => x.Id == entityId).Select(x => x.RowVersion).SingleAsync()
            : db.OrganizationUnits.AsNoTracking().Where(x => x.Id == entityId).Select(x => x.RowVersion).SingleAsync();
    }

    private static void AssertIntent(JsonNode intent, string[] requested, string[] changed)
    {
        Assert.Equal(requested, intent["RequestedProperties"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(changed, intent["ChangedProperties"]!.AsArray().Select(x => x!.GetValue<string>()));
    }
}
