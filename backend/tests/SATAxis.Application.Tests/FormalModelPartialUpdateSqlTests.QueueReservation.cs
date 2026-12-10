using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class FormalModelPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LaborRolePendingChangeAllowsHeartbeatAndProgressBeforeBusinessCommit()
        => VerifyLaborRoleQueueReservationAsync(ExecutionOperationTypes.UpdateAttributes);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LaborRolePendingDeletionAllowsHeartbeatAndProgressBeforeBusinessCommit()
        => VerifyLaborRoleQueueReservationAsync(ExecutionOperationTypes.Delete);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LaborRoleUnchangedSaveAllowsUnrelatedHeartbeatBeforeBusinessCommit()
        => VerifyLaborRoleQueueReservationAsync(null);

    private static async Task VerifyLaborRoleQueueReservationAsync(string? pendingOperation)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        const string worker = "Worker de prueba de Rol Laboral";
        Guid roleId;
        long jobId;
        string originalVersion;
        await using (var seed = fixture.CreateContext())
        {
            var role = new LaborRole { Code = "RESERVA", Name = "Original", Status = "Active" };
            seed.AddRange(role, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await seed.SaveChangesAsync();
            roleId = role.PublicId;
            var service = LaborService(seed);
            var current = (await service.GetAsync(roleId))!;
            originalVersion = current.RowVersion;
            ExecutionQueueItem job;
            if (pendingOperation is not null)
            {
                await service.SaveAsync(roleId,
                    PutLaborRoleModelRequest.From(current).ToSaveRequest() with { Name = "Propuesto" });
                job = await seed.ExecutionQueueItems.SingleAsync();
                job.OperationType = pendingOperation;
            }
            else
            {
                job = new ExecutionQueueItem
                {
                    QueueName = "certification", JobType = "CertificationCampaign.Execute",
                    EntityType = nameof(CertificationCampaign), EntityId = 1
                };
                seed.Add(job);
            }
            job.Status = ExecutionQueueStatuses.Running;
            job.LockedByWorkerName = worker;
            job.StartedAt = DateTimeOffset.UtcNow;
            job.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await seed.SaveChangesAsync();
            jobId = job.Id;
        }

        await using (var business = fixture.CreateContext())
        {
            await SataxisEfTransaction.ExecuteAsync(business, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(business, token);
                var service = LaborService(business);
                var current = (await service.GetAsync(roleId, token))!;
                Assert.Equal("Original", current.Name);
                Assert.Equal(originalVersion, current.RowVersion);
                var request = PutLaborRoleModelRequest.From(current).ToSaveRequest();
                if (pendingOperation is null)
                {
                    var unchanged = await service.SaveAsync(roleId, request, token);
                    Assert.Equal(originalVersion, unchanged.RowVersion);
                }
                else
                {
                    Assert.NotEmpty(current.GovernedOperations);
                    var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        service.SaveAsync(roleId, request with { Description = "No debe aplicarse" }, token));
                    Assert.Contains(pendingOperation == ExecutionOperationTypes.Delete
                        ? "eliminación pendiente" : "cambio pendiente", blocked.Message);
                }

                Assert.NotNull(business.Database.CurrentTransaction);
                await using var runtime = fixture.CreateContext();
                var queue = new ExecutionQueueService(runtime);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await queue.HeartbeatByInternalIdAsync(jobId, worker, TimeSpan.FromMinutes(10), timeout.Token);
                var progress = await queue.UpdateOwnedProgressByInternalIdAsync(jobId, worker, TimeSpan.FromMinutes(10),
                    new(42, 2, 10, "Validando dependencias del Rol Laboral"), timeout.Token);
                Assert.NotNull(progress);
                Assert.Equal(42, progress!.ProgressPercent);
                Assert.Equal(ExecutionQueueStatuses.Running, progress.Status);
            }, isolationLevel: IsolationLevel.Serializable);
        }

        await using var verify = fixture.CreateContext();
        var savedJob = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == jobId);
        Assert.Equal(worker, savedJob.LockedByWorkerName);
        Assert.Equal(42, savedJob.ProgressPercent);
        Assert.Equal(2L, savedJob.ProgressCurrent);
        Assert.Equal(10L, savedJob.ProgressTotal);
        var savedRole = await verify.LaborRoles.SingleAsync(x => x.PublicId == roleId);
        Assert.Equal("Original", savedRole.Name);
        Assert.Equal(string.Empty, savedRole.Description);
        Assert.Equal(originalVersion, Convert.ToBase64String(savedRole.RowVersion));
        Assert.False(await verify.AccessChangeEntitySnapshots.AnyAsync(x => x.AppliedAt.HasValue));
    }
}
