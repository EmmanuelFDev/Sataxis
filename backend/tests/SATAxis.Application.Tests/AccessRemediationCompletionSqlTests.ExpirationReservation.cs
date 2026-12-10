using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpirationProbeDoesNotReserveTheModelWhileWaitingForUncommittedSources(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await PrepareExpiringTaskAsync(fixture, seed);
        var now = DateTimeOffset.UtcNow;
        long sourceId;
        await using (var setup = fixture.CreateContext())
        {
            if (role)
            {
                var source = await setup.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceReference == "vencimiento-concurrente");
                sourceId = source.Id; source.ValidUntil = now.AddDays(1);
            }
            else
            {
                var source = await setup.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceReference == "vencimiento-concurrente");
                sourceId = source.Id; source.ValidUntil = now.AddDays(1);
            }
            await setup.SaveChangesAsync();
        }
        await using var writer = fixture.CreateContext();
        await using var transaction = await writer.Database.BeginTransactionAsync();
        if (role)
            await writer.Database.ExecuteSqlInterpolatedAsync($"UPDATE [sataxis].[AccountTechnicalRoleAssignmentSource] SET ValidUntil={now.AddMinutes(-1)} WHERE Id={sourceId}");
        else
            await writer.Database.ExecuteSqlInterpolatedAsync($"UPDATE [sataxis].[AccountTechnicalPermissionAssignmentSource] SET ValidUntil={now.AddMinutes(-1)} WHERE Id={sourceId}");

        await using var discovery = fixture.CreateContext();
        await discovery.Database.OpenConnectionAsync();
        var discoverySession = ((SqlConnection)discovery.Database.GetDbConnection()).ServerProcessId;
        var writerSession = ((SqlConnection)writer.Database.GetDbConnection()).ServerProcessId;
        var recipients = new ApplicationConnectorAccountRecipientAccessService(discovery,
            new EffectiveAccessCalculationService(discovery), new AccessGovernancePolicyService(discovery),
            PartialUpdateSqlFixture.Audit(discovery), new ExecutionQueueService(discovery));
        var probe = new AccountTechnicalPermissionAssignmentExpirationService(discovery, recipients).DiscoverDueAsync(now);
        try
        {
            await using var monitor = fixture.CreateContext();
            var waiting = false;
            var watch = Stopwatch.StartNew();
            while (!waiting && watch.Elapsed < TimeSpan.FromSeconds(5))
            {
                waiting = await monitor.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE session_id={discoverySession} AND blocking_session_id={writerSession} AND wait_type LIKE 'LCK%'").SingleAsync() > 0;
                if (!waiting) await Task.Delay(30);
            }
            Assert.True(waiting, "La preparación debe alcanzar una espera SQL real sobre la fuente sin confirmar.");
            await using var independent = fixture.CreateContext();
            await SataxisEfTransaction.ExecuteAsync(independent,
                ct => ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(independent, ct, retryBeforeBusiness: true))
                .WaitAsync(TimeSpan.FromSeconds(8));
            Assert.False(probe.IsCompleted);
        }
        finally
        {
            await transaction.RollbackAsync();
            await probe;
        }
        Assert.Equal(0, await probe);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.Where(x => x.RequestSource == TechnicalAccessExpirationRegistration.Source).ToArrayAsync());
        if (role)
            Assert.Null((await verify.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.Id == sourceId)).ClosedAt);
        else
            Assert.Null((await verify.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.Id == sourceId)).ClosedAt);
    }
}
