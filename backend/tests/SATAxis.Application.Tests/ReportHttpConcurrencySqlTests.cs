using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportHttpConcurrencySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectQueryAndGenerationShareTheirPermitAndRecoverAfterItIsReleased()
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = 429;
                ReportRequestLimits.Configure(options, new ConfigurationBuilder().Build());
            }),
            ConfigureApplication = app => { app.UseRouting(); app.UseRateLimiter(); }
        };
        await fixture.InitializeAsync();
        await using (var seed = fixture.CreateContext())
        {
            seed.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
            await seed.SaveChangesAsync();
        }
        var gate = new ReadGate();
        await fixture.StartAsync(provider => new ReportsController(null!,
            new ReportService(provider.GetRequiredService<SataxisDbContext>()), null!), gate);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = new ReportQueryRequest("PLATFORM_CHANGE_EVIDENCE");
        var first = fixture.Client.PostAsJsonAsync("/api/reports/query", request);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            using var rejectedQuery = await fixture.Client.PostAsJsonAsync("/api/reports/query", request);
            Assert.Equal(HttpStatusCode.TooManyRequests, rejectedQuery.StatusCode);
            using var rejectedGeneration = await fixture.Client.PostAsJsonAsync("/api/reports/generate", new
                { reportCode = "PLATFORM_CHANGE_EVIDENCE", format = "CSV" });
            Assert.Equal(HttpStatusCode.TooManyRequests, rejectedGeneration.StatusCode);
            Assert.Equal(1, gate.Matches);
        }
        finally { gate.Release.TrySetResult(); }
        using var completed = await first;
        Assert.True(completed.StatusCode == HttpStatusCode.OK, await completed.Content.ReadAsStringAsync());
        using var recovered = await fixture.Client.PostAsJsonAsync("/api/reports/query", request);
        Assert.True(recovered.StatusCode == HttpStatusCode.OK, await recovered.Content.ReadAsStringAsync());
    }

    private sealed class ReadGate : DbCommandInterceptor
    {
        private int _matches;
        public int Matches => Volatile.Read(ref _matches);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SystemParameter", StringComparison.Ordinal)
                && Interlocked.Increment(ref _matches) == 1)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
