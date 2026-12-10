using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqlCancellationAfterReadingMembershipPreventsWrite(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        var control = new CancelAtMutationBoundary(fixture, seed.QueueId);
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(control).Options);
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
        // La solicitud se publica desde otra conexión después de leer la membresía real,
        // cuando el ejecutor vuelve a consultar el control antes del ALTER ROLE.
        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)));
        Assert.True(control.Requested);
        Assert.Equal("EXECUTION_CONTROL_REQUESTED", failure.ErrorCode);
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(failure.ResultJson), failure.ResultJson);
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id JOIN sys.database_principals u ON u.principal_id=m.member_principal_id WHERE r.name=N'rol_retorno' AND u.name=N'cuenta_retorno'", sql);
        Assert.Equal(1, await command.ExecuteScalarAsync());
        await using var check = fixture.CreateContext();
        var closed = await new ExecutionQueueService(check).CompleteOwnedByInternalIdAsync(seed.QueueId, "worker-prueba",
            new(false, failure.ResultJson, failure.Message));
        Assert.Equal("Cancelled", closed!.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapControlDuringReadPreventsSubmission(bool pause)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); target.HoldRead();
        var seed = await ConfigureSapTaskAsync(fixture, target, false);
        await using var db = fixture.CreateContext();
        var running = SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        try
        {
            await target.WaitUntilEnteredAsync();
            await using var writer = fixture.CreateContext();
            await writer.ExecutionQueueItems.Where(x => x.Id == seed.QueueId).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.CancelRequested, !pause).SetProperty(x => x.PauseRequested, pause));
        }
        finally { target.Release(); }
        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() => running);
        Assert.Equal("EXECUTION_CONTROL_REQUESTED", failure.ErrorCode);
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(failure.ResultJson));
        await using var check = fixture.CreateContext();
        Assert.Equal(0, target.Attempts);
        Assert.Empty(await check.Set<SATAxis.Domain.Entities.SapRoleWriteAttempt>().ToArrayAsync());
        var saved = await new ExecutionQueueService(check).CompleteOwnedByInternalIdAsync(seed.QueueId, "worker-prueba",
            new(false, failure.ResultJson, failure.Message));
        Assert.Equal(pause ? "Paused" : "Cancelled", saved!.Status);
        check.ChangeTracker.Clear();
        Assert.Equal(pause ? "Failed" : "Cancelled", (await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
        Assert.Contains(target.Roles, x => x.RoleName == "Z_OBJETIVO");
    }

    private sealed class CancelAtMutationBoundary(PartialUpdateSqlFixture fixture, long queueId) : DbCommandInterceptor
    {
        public bool Requested { get; private set; }
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!Requested && command.CommandText.Contains("SATAxis: comprobar control antes de modificar plataforma", StringComparison.Ordinal))
            {
                Requested = true;
                await using var writer = fixture.CreateContext();
                await writer.ExecutionQueueItems.Where(x => x.Id == queueId).ExecuteUpdateAsync(update =>
                    update.SetProperty(x => x.CancelRequested, true), cancellationToken);
            }
            return result;
        }
    }
}
