using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PermissionProposalCanCreateItsOwnResourceWithoutChangingThePreviousOne()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var model = (await Service(db).GetTechnicalPermissionAsync(seed.Permission))!;
            var request = PutTechnicalPermissionRequest.From(model).ToSaveRequest() with
            {
                TechnicalAccessResourceId = null,
                Resource = new PutTechnicalPermissionResourceRequest
                {
                    Code = "NUEVO",
                    ResourceType = model.Resource!.ResourceType,
                    ExternalReference = "GRUPO_FICTICIO_NUEVO",
                    ExternalReferenceType = model.Resource.ExternalReferenceType,
                    ExternalScope = model.Resource.ExternalScope,
                    ResourcePath = model.Resource.ResourcePath
                }
            };
            await Service(db).SaveTechnicalPermissionAsync(seed.Permission, request);
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            taskId = task.Id; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            await Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
        await using (var db = fixture.CreateContext())
        {
            var model = (await Service(db).GetTechnicalPermissionAsync(seed.Permission))!;
            Assert.Equal("GRUPO_FICTICIO_NUEVO", model.Resource.ExternalReference);
            Assert.Equal("GRUPO_FICTICIO", (await db.TechnicalAccessResources.SingleAsync(x => x.Code == "RESOURCE")).ExternalReference);
            var version = model.RowVersion;
            var count = await db.TechnicalAccessResources.CountAsync();
            await Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
            db.ChangeTracker.Clear();
            Assert.Equal(version, (await Service(db).GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
            Assert.Equal(count, await db.TechnicalAccessResources.CountAsync());
        }
    }

    private static async Task AssertTechnicalProposalIntegrityAsync(PartialUpdateSqlFixture fixture, long taskId,
        bool role, Guid id, bool alreadyApplied = false)
    {
        string originalPayload, originalAfter, originalOperation, originalJob, originalResult, version;
        int audits, tasks;
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            originalPayload = task.PayloadJson; originalOperation = task.OperationType; originalJob = task.JobType;
            originalResult = task.ResultJson;
            originalAfter = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson;
            version = (await ReadPutAsync(db, role, id)).ToJsonString();
            audits = await db.AuditLogs.CountAsync(); tasks = await db.ExecutionQueueItems.CountAsync();
        }
        for (var scenario = 0; scenario < 12; scenario++)
        {
            var payload = JsonNode.Parse(originalPayload)!.AsObject();
            var after = JsonNode.Parse(originalAfter)!.AsObject();
            var definition = JsonNode.Parse(payload["modelDefinitionJson"]!.GetValue<string>())!.AsObject();
            var operation = originalOperation;
            var job = originalJob;
            switch (scenario)
            {
                case 0: after["Id"] = after["Id"]!.GetValue<long>() + 1000; break;
                case 1: after["IsDeleted"] = true; break;
                case 2: after.Remove("Name"); break;
                case 3: after[role ? "Action" : "MaterializationMode"] = "Campo de otra entidad"; break;
                case 4: operation = ExecutionOperationTypes.Create; break;
                case 5:
                case 6:
                    operation = scenario == 5 ? ExecutionOperationTypes.Create : ExecutionOperationTypes.Delete;
                    payload.Remove("baseRowVersion"); payload.Remove("updateIntent");
                    break;
                case 7: job = role ? ExecutionQueueTypes.PermissionModelApplication : ExecutionQueueTypes.RoleModelApplication; break;
                case 8: definition["RowVersion"] = "AQIDBAUGBwg="; break;
                case 9:
                    if (role) definition["Operations"] = new JsonArray(new JsonObject { ["OperationType"] = "Query", ["ConfigurationSource"] = "Override" });
                    else definition["Operations"]![0]!["CommandTemplate"] = "Comando no aprobado";
                    break;
                case 10:
                    if (role) definition["RoleRelations"] = new JsonArray(new JsonObject
                        { ["ContributingTechnicalRoleId"] = id, ["RelationKind"] = "Include" });
                    else definition["Resource"]!["ExternalReference"] = "OTRO_GRUPO_FICTICIO";
                    break;
                case 11:
                    if (role) after["TechnicalPlatformId"] = (after["TechnicalPlatformId"]?.GetValue<long>() ?? 0) + 1000;
                    else after["Resource"]!["ExternalReference"] = "OTRO_GRUPO_FICTICIO";
                    break;
            }
            payload["afterJson"] = after.ToJsonString();
            payload["modelDefinitionJson"] = definition.ToJsonString();
            await using (var db = fixture.CreateContext())
            {
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.PayloadJson = payload.ToJsonString(); task.OperationType = operation; task.JobType = job;
                (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = after.ToJsonString();
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId));
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(version, (await ReadPutAsync(db, role, id)).ToJsonString());
                Assert.Equal(audits, await db.AuditLogs.CountAsync());
                Assert.Equal(tasks, await db.ExecutionQueueItems.CountAsync());
                Assert.Equal(originalResult, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson);
                Assert.Equal(alreadyApplied, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt.HasValue);
            }
        }
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            task.PayloadJson = originalPayload; task.OperationType = originalOperation; task.JobType = originalJob;
            (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = originalAfter;
            await db.SaveChangesAsync();
        }
    }

    private sealed class FailingProposalApplicationAudit(IAuditWriter inner) : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => action == "ApplyTechnicalModelProposal" ? throw new InvalidOperationException("Fallo simulado al auditar la aplicación durable.")
                : inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                    cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
    }
}
