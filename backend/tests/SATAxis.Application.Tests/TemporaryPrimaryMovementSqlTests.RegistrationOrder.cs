using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task OrganizationalClosureWaitsForGlobalReservationWithoutHoldingPersonOrMovementLocks()
        => VerifyOrganizationalRegistrationOrderAsync("ApplyClose");

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("PrepareClose")]
    [InlineData("PrepareFutureCancellation")]
    [InlineData("ApplyFutureCancellation")]
    [InlineData("PrepareAssignment")]
    [InlineData("ApplyAssignment")]
    [InlineData("PreparePrimary")]
    [InlineData("ApplyPrimary")]
    public Task OrganizationalAssignmentsUseTheSameGlobalReservationOrder(string operation)
        => VerifyOrganizationalRegistrationOrderAsync(operation);

    private static async Task VerifyOrganizationalRegistrationOrderAsync(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var at = DateTimeOffset.UtcNow.AddDays(1);
        long personId, assignmentId = 0, taskId = 0;
        Guid assignmentPublicId = Guid.Empty;
        await using (var prepare = fixture.CreateContext())
        {
            personId = (await prepare.Persons.SingleAsync()).Id;
            if (!operation.EndsWith("Assignment", StringComparison.Ordinal))
            {
                var pair = await prepare.OrganizationUnitPositions.SingleAsync(row => row.PublicId == seed.Target);
                var assignment = new PersonOrganizationalAssignment
                {
                    PersonId = personId, OrganizationUnitPositionId = pair.Id, IsPrimary = false,
                    ValidFrom = operation.EndsWith("FutureCancellation", StringComparison.Ordinal)
                        ? at : DateTimeOffset.UtcNow.AddDays(-1)
                };
                prepare.Add(assignment); await prepare.SaveChangesAsync();
                assignmentId = assignment.Id; assignmentPublicId = assignment.PublicId;
            }
            if (operation.StartsWith("Apply", StringComparison.Ordinal))
            {
                var service = Service(prepare);
                var response = operation switch
                {
                    "ApplyClose" => await service.CloseAsync(assignmentPublicId, new(at, "Cierre concurrente")),
                    "ApplyFutureCancellation" => await service.CancelFutureAsync(assignmentPublicId, new("Cancelar futuro")),
                    "ApplyAssignment" => await service.CreateAsync(new(seed.Person, seed.Target, false, at, null)),
                    _ => await service.MakePrimaryAsync(assignmentPublicId, new(at, "Cambiar principal"))
                };
                Assert.Equal(operation == "ApplyPrimary" ? UseCaseHttpStatus.Accepted : UseCaseHttpStatus.Created, response.Status);
                taskId = await RunningAsync(prepare, operation == "ApplyAssignment" ? ExecutionOperationTypes.AssignRelation
                    : operation == "ApplyPrimary" ? ExecutionOperationTypes.UpdateAttributes : ExecutionOperationTypes.Delete);
            }
        }
        var probe = new OrganizationalRegistrationProbe();
        await using var contender = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(probe).Options, PartialUpdateSqlFixture.CurrentUser());
        await using var holder = fixture.CreateContext();
        await using var transaction = await holder.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(holder, default);
        Task<UseCaseResponse>? applying = null;
        var released = false;
        try
        {
            applying = ApplyAsync();
            await probe.Attempt.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Una tarea que espera la reserva global no puede retener antes el bloqueo
            // de esta Persona ni lecturas serializables de otros movimientos.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(holder, personId, timeout.Token);
            Assert.False(applying.IsCompleted, "La operación debe seguir esperando la reserva del modelo.");
            await transaction.CommitAsync(); released = true;
            var result = await applying.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True((int)result.Status < 400, System.Text.Json.JsonSerializer.Serialize(result.Value));
            if (operation.StartsWith("Apply", StringComparison.Ordinal))
                Assert.NotNull((await holder.AccessChangeEntitySnapshots.AsNoTracking()
                    .SingleAsync(row => row.ExecutionQueueItemId == taskId)).AppliedAt);
        }
        finally
        {
            if (!released) await transaction.RollbackAsync();
            if (applying is not null)
                try { await applying.WaitAsync(TimeSpan.FromSeconds(20)); } catch { /* Conservar el fallo original y liberar el fixture. */ }
        }

        async Task<UseCaseResponse> ApplyAsync()
        {
            var service = Service(contender);
            switch (operation)
            {
                case "ApplyClose": return await service.ApplyCloseByInternalIdAsync(assignmentId, at, taskId);
                case "ApplyFutureCancellation": return await service.ApplyCancelFutureByInternalIdAsync(assignmentId, taskId);
                case "ApplyAssignment":
                case "ApplyPrimary":
                    await service.ApplyDefinitionByInternalTaskIdAsync(taskId);
                    return UseCaseResponse.Ok(new { applied = true });
                case "PrepareClose": return await service.CloseAsync(assignmentPublicId, new(at, "Cierre concurrente"));
                case "PrepareFutureCancellation": return await service.CancelFutureAsync(assignmentPublicId, new("Cancelar futuro"));
                case "PrepareAssignment": return await service.CreateAsync(new(seed.Person, seed.Target, false, at, null));
                default: return await service.MakePrimaryAsync(assignmentPublicId, new(at, "Cambiar principal"));
            }
        }
    }

    private sealed class OrganizationalRegistrationProbe : DbCommandInterceptor
    {
        internal TaskCompletionSource Attempt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SATAxis.ExecutionQueue.ModelRegistration", StringComparison.Ordinal))
                Attempt.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
}
