using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SoDGuardWaitsForRegistrationBeforeReadingBusinessRowsAndKeepsWorkerProgressFree()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var setup = fixture.CreateContext();
        var seed = await SeedAsync(setup); await AssignAsync(setup, seed, 0); seed.Position.Status = "Inactive"; await setup.SaveChangesAsync();
        var models = Models(setup); var current = (await models.GetAsync(seed.Position.PublicId))!;
        await models.SaveAsync(current.Id, new(current.Code, current.Name, current.Description, current.Criticality,
            "Active", current.LaborRoles.Select(x => x.Id).ToArray(), current.RowVersion, "Activación con captura SoD"));
        var task = await setup.ExecutionQueueItems.SingleAsync(); await RunAsync(setup, task);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var holder = fixture.CreateContext(); await holder.Database.OpenConnectionAsync();
        await holder.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 1500;");
        await using var guarded = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new FormalRegistrationObserver(attempted)).Options);
        var maintenance = SataxisEfTransaction.ExecuteAsync(holder, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(holder, ct); locked.TrySetResult();
            await attempted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var person = await holder.Persons.SingleAsync(x => x.Id == seed.People[0].Id, ct);
            person.FirstName = "Nombre corregido en otra conexión"; await holder.SaveChangesAsync(ct); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var activation = new SoDActivationGuard(guarded).ExecuteAsync(task.Id, async ct =>
        {
            await Models(guarded).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct); await AssertProgressAsync(fixture, task.Id); return true;
        });
        await Task.WhenAll(maintenance, activation);
        await using var verify = fixture.CreateContext(); Assert.Equal("Active", (await verify.Positions.SingleAsync()).Status);
        Assert.Equal("Nombre corregido en otra conexión", (await verify.Persons.SingleAsync(x => x.Id == seed.People[0].Id)).FirstName);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, InlineData("Context"), InlineData("LinkCreate"), InlineData("LinkUpdate"), InlineData("Unit"), Trait("Category", "LiveConnector")]
    public async Task FormalApplicationReloadsAStaleTrackedEntityAfterAnotherConnectionChangesIt(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var stale = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(stale, kind); var original = await FormalModelVersionAsync(stale, command);
        var task = await stale.ExecutionQueueItems.SingleAsync(); await RunAsync(stale, task);
        await using (var concurrent = fixture.CreateContext())
        {
            if (kind == "Unit") (await concurrent.OrganizationUnits.SingleAsync(x => x.Id == command.EntityId)).Name = "Edición concurrente confirmada";
            else if (kind == "Context") (await concurrent.OrganizationUnitPositions.SingleAsync(x => x.Id == command.EntityId)).UpdatedAt = DateTimeOffset.UtcNow;
            else (await concurrent.PositionLaborRoles.SingleAsync(x => x.Id == command.EntityId)).Status = "Inactive";
            await concurrent.SaveChangesAsync();
        }
        Assert.NotEqual(original, await FormalModelVersionAsync(stale, command));
        await Assert.ThrowsAnyAsync<Exception>(() => ApplyFormalModelCaseAsync(stale, command));
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        if (kind == "Unit") Assert.Equal("Edición concurrente confirmada", (await verify.OrganizationUnits.SingleAsync(x => x.Id == command.EntityId)).Name);
        else if (kind != "Context") Assert.Equal("Inactive", (await verify.PositionLaborRoles.SingleAsync(x => x.Id == command.EntityId)).Status);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ConcurrentUnitAndGeneralRoleRegistrationsKeepOnlyOnePendingProposal(bool unitFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var firstDb = fixture.CreateContext();
        var seed = await SeedAsync(firstDb); var (requester, _) = await ActorsAsync(firstDb);
        var command = (await FormalUnitRequestAsync(firstDb, seed)) with { Name = "Nombre propuesto" };
        var unitId = (await firstDb.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId)).PublicId;
        var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var secondDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new FormalRegistrationObserver(attempted)).Options);
        await secondDb.Database.OpenConnectionAsync();
        Task<UseCaseResponse> Register(SataxisDbContext db, bool unit)
        {
            var tasks = new AccessChangeTaskApplicationService(db, new Actor(requester)); var audit = PartialUpdateSqlFixture.Audit(db);
            return unit ? new OrganizationTreeAdministrationService(db, null!, tasks, audit).UpdateAsync("unit", unitId, command)
                : new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!)
                    .SavePositionLaborRoleAsync(null, new(seed.Position.PublicId, seed.Roles[1].PublicId, "Active"));
        }
        var first = SataxisEfTransaction.ExecuteAsync(firstDb, async ct =>
        {
            var result = await Register(firstDb, unitFirst); Assert.True((int)result.Status < 400);
            registered.TrySetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(15)); return result;
        }, isolationLevel: IsolationLevel.Serializable);
        Task<UseCaseResponse>? second = null;
        try
        {
            await registered.Task.WaitAsync(TimeSpan.FromSeconds(10)); second = Register(secondDb, !unitFirst);
            await attempted.Task.WaitAsync(TimeSpan.FromSeconds(5)); await Task.Delay(150);
            Assert.False(second.IsCompleted); release.TrySetResult(); await first;
            Assert.Equal(UseCaseHttpStatus.Conflict, (await second.WaitAsync(TimeSpan.FromSeconds(10))).Status);
        }
        finally
        {
            release.TrySetResult(); await first;
            if (second is not null) await second;
        }
        await using var verify = fixture.CreateContext(); Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync()); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private sealed class FormalRegistrationObserver(TaskCompletionSource attempted) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal)) attempted.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
}
