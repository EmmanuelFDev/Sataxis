using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Scheduling;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DestinationProtectsOnlyItsPhysicalDependenciesUntilVerified(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var connection = await db.TechnicalConnections.SingleAsync();
        var resource = await db.TechnicalAccessResources.SingleAsync();
        var link = await db.BusinessApplicationConnectors.SingleAsync();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var work = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        (string Type, long Id)[] dependencies =
        [
            (nameof(TechnicalConnection), connection.Id),
            (nameof(TechnicalAccessResource), resource.Id),
            (nameof(BusinessApplicationConnector), link.Id)
        ];
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var destination = Assert.Single(await ModelChangeAdmissionGuard.ActiveEffectsAsync(db, default)).Destination;
            foreach (var (type, id) in dependencies)
            {
                var model = new ExecutionQueueItem { JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
                    EntityId = id, EntityType = type, OperationType = ExecutionOperationTypes.UpdateAttributes, PayloadJson = "{}" };
                Assert.True(await ModelChangeAdmissionGuard.IntersectsModelAsync(db, model, destination, default));
                model.EntityId = id + 100;
                Assert.False(await ModelChangeAdmissionGuard.IntersectsModelAsync(db, model, destination, default));
                var conflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                    ModelChangeAdmissionGuard.RequireWriteAsync(db, type, id, default));
                Assert.Equal("DestinationVerification", conflict.ConflictCause);
                Assert.Equal(task.PublicId, conflict.Blocker?.Id);
                Assert.Equal("Running", conflict.Blocker?.Phase);
                await ModelChangeAdmissionGuard.RequireWriteAsync(db, type, id + 100, default);
            }
            var intent = new UpdateIntent(["description"], ["description"]);
            await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(TechnicalConnection), connection.Id, default, intent);
            Assert.False(await ModelChangeAdmissionGuard.IntersectsModelAsync(db, new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, EntityType = nameof(TechnicalConnection),
                EntityId = connection.Id, OperationType = ExecutionOperationTypes.UpdateAttributes,
                PayloadJson = JsonSerializer.Serialize(new { updateIntent = intent })
            }, destination, default));

            // Sólo la plantilla del destino activo debe reservar la descripción.
            var permissionOperation = await db.TechnicalPermissionOperations.SingleAsync(x => x.OperationType == "Revoke");
            var roleOperation = await db.TechnicalRoleOperations.SingleAsync(x => x.OperationType == "Revoke");
            var applicationId = task.BusinessApplicationId!.Value;
            var modelEdit = new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, EntityType = nameof(BusinessApplication),
                EntityId = applicationId, OperationType = ExecutionOperationTypes.UpdateAttributes,
                PayloadJson = JsonSerializer.Serialize(new { updateIntent = intent })
            };
            async Task CheckDescriptionAsync(bool reserved)
            {
                Assert.Equal(reserved, await ModelChangeAdmissionGuard.IntersectsModelAsync(db, modelEdit, destination, default));
                Task Edit() => ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(BusinessApplication), applicationId, default, intent);
                if (reserved)
                {
                    var blocker = await Assert.ThrowsAsync<ResourceVersionConflictException>(Edit);
                    Assert.Equal("DestinationVerification", blocker.ConflictCause);
                    Assert.Equal(task.PublicId, blocker.Blocker?.Id);
                }
                else await Edit();
            }
            permissionOperation.CommandTemplate = role ? "SELECT @ApplicationDescription" : "SELECT @PermissionDescription";
            roleOperation.CommandTemplate = role ? "SELECT @RoleDescription" : "SELECT @ApplicationDescription";
            await db.SaveChangesAsync();
            await CheckDescriptionAsync(false);
            var target = role ? nameof(TechnicalRole) : nameof(TechnicalPermission);
            var targetId = role ? roleOperation.TechnicalRoleId : permissionOperation.TechnicalPermissionId;
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                ModelChangeAdmissionGuard.RequireWriteAsync(db, target, targetId, default, intent));
            permissionOperation.CommandTemplate = "SELECT @applicationDescription";
            roleOperation.CommandTemplate = "SELECT {{ ApplicationDescription }}";
            await db.SaveChangesAsync();
            await CheckDescriptionAsync(true);
            await ModelChangeAdmissionGuard.RequireWriteAsync(db, target, targetId, default, intent);

            // La misma plantilla de retiro no participa en la concesión.
            var revoke = task.RemediationType;
            task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
            await db.SaveChangesAsync();
            destination = Assert.Single(await ModelChangeAdmissionGuard.ActiveEffectsAsync(db, default)).Destination;
            await CheckDescriptionAsync(false);
            task.RemediationType = revoke;
            await db.SaveChangesAsync();
            destination = Assert.Single(await ModelChangeAdmissionGuard.ActiveEffectsAsync(db, default)).Destination;

            work.Status = ExecutionQueueStatuses.Failed;
            work.ResultJson = """{"externalMutationStarted":true}""";
            task.Status = AccessRemediationStatuses.Failed;
            await db.SaveChangesAsync();
            var unresolved = await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(TechnicalAccessResource), resource.Id, default));
            Assert.Equal("VerificationPending", unresolved.Blocker?.Phase);
            await CheckDescriptionAsync(true);
            task.Status = AccessRemediationStatuses.Verified;
            await db.SaveChangesAsync();
            await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(BusinessApplication), applicationId, default, intent);
            foreach (var (type, id) in dependencies)
                await ModelChangeAdmissionGuard.RequireWriteAsync(db, type, id, default);
            await transaction.RollbackAsync();
        });

        // Probar también el reclamo real en ambos órdenes, sin ejecutar el trabajo sintético.
        await using var check = fixture.CreateContext();
        var queue = new ExecutionQueueService(check, await ChangeTaskTestActor.CreateAsync(check), PartialUpdateSqlFixture.Audit(check));
        var settings = await queue.GetSettingsAsync();
        await queue.UpdateSettingsAsync(PutWorkerSettingsRequest.From(settings with
        {
            Threads = 2, PollIntervalSeconds = 1,
            Queues = settings.Queues.Select(x => x.QueueName == ExecutionQueueNames.IamAccess
                ? x with { Enabled = true, MaxConcurrency = 2 } : x).ToArray()
        }));
        var access = await check.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        var edit = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
            EntityType = nameof(TechnicalConnection), EntityId = connection.Id,
            OperationType = ExecutionOperationTypes.UpdateAttributes, PayloadJson = "{}",
            Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "worker-modelo",
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), Attempts = 1, CorrelationId = "edicion"
        };
        check.Add(edit);
        var pending = role ? access : edit;
        var running = role ? edit : access;
        pending.Status = ExecutionQueueStatuses.Queued;
        pending.Attempts = 0;
        pending.LockedUntil = null;
        pending.LockedByWorkerName = "";
        await check.SaveChangesAsync();
        Assert.Null(await queue.ClaimNextAsync("worker-destino", TimeSpan.FromMinutes(10)));
        var blocked = await check.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == pending.Id);
        Assert.Equal(running.Id, blocked.WaitingForExecutionQueueItemId);
        Assert.Contains("destino de acceso", blocked.WaitingForResource);
        Assert.Equal(0, blocked.Attempts);
        await check.ExecutionQueueItems.Where(x => x.Id == running.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.Status, ExecutionQueueStatuses.Completed));
        var next = await queue.ClaimNextAsync("worker-destino", TimeSpan.FromMinutes(10));
        Assert.NotNull(next);
        Assert.Equal(pending.Id, next.Id);
    }
}
