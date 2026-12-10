using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueRecoveryConcurrencySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LegacyAndCurrentClaimsProtectBothOrdersOfSharedSapIdentity()
    {
        const string peer = "SATAXIS_TEST_PREVIOUS_QUEUE_ASSEMBLY";
        const string databases = "SATAXIS_TEST_QUEUE_DATABASES";
        var module = typeof(ExecutionQueueService).Module.ModuleVersionId.ToString("N");
        if (Environment.GetEnvironmentVariable(databases) is { } input)
        {
            var pair = input.Split('|');
            Assert.Equal(3, pair.Length);
            Assert.NotEqual(module, pair[0]);
            await using var second = PartialUpdateSqlFixture.OpenWorkerPeer(pair[1]);
            await using var first = PartialUpdateSqlFixture.OpenWorkerPeer(pair[2]);
            await CheckClaims(second, first);
            return;
        }

        await using var currentFirst = new PartialUpdateSqlFixture();
        await using var previousFirst = new PartialUpdateSqlFixture();
        await currentFirst.InitializeAsync();
        await previousFirst.InitializeAsync();
        await using var a = currentFirst.CreateContext();
        await using var b = previousFirst.CreateContext();
        await SeedPersonWritersAsync(a, true, "001:PRUEBA");
        await SeedPersonWritersAsync(b, true, "001:PRUEBA");
        Assert.NotNull(await new ExecutionQueueService(a).ClaimNextAsync("current", TimeSpan.FromMinutes(5)));
        var work = await a.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Attempts == 1);
        Assert.Equal(2, work.ResourceKeysJson.Split("external-identity:").Length - 1);
        if (Environment.GetEnvironmentVariable(peer) is { Length: > 0 } assembly)
        {
            // El segundo host carga la misma prueba junto a los binarios anteriores.
            // Sólo se intercambian nombres de bases efímeras, validados por OpenWorkerPeer.
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(assembly);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={GetType().FullName}.{nameof(LegacyAndCurrentClaimsProtectBothOrdersOfSharedSapIdentity)}");
            start.Environment[databases] = string.Join('|', module, a.Database.GetDbConnection().Database, b.Database.GetDbConnection().Database);
            using var process = Process.Start(start)!;
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Assert.Equal(0, process.ExitCode);
            }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        }
        else await CheckClaims(currentFirst, previousFirst);

        // El reclamo usa otra sesión, igual que el siguiente pulso del Worker.
        // La que creó la cola todavía conserva versiones anteriores a la toma del otro proceso.
        await using var current = previousFirst.CreateContext();
        Assert.Null(await new ExecutionQueueService(current).ClaimNextAsync("current", TimeSpan.FromMinutes(5)));
        foreach (var db in new[] { a, b })
        {
            var rows = await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync();
            var owner = Assert.Single(rows, x => x.Attempts == 1);
            var waiting = Assert.Single(rows, x => x.Attempts == 0);
            Assert.Equal(owner.Id, waiting.WaitingForExecutionQueueItemId);
            Assert.Equal("ResourceBusy", waiting.WaitingReasonCode);
        }

        static async Task CheckClaims(PartialUpdateSqlFixture second, PartialUpdateSqlFixture first)
        {
            await using var blocked = second.CreateContext();
            await using var free = first.CreateContext();
            Assert.Null(await new ExecutionQueueService(blocked).ClaimNextAsync("peer", TimeSpan.FromMinutes(5)));
            Assert.NotNull(await new ExecutionQueueService(free).ClaimNextAsync("peer", TimeSpan.FromMinutes(5)));
        }
    }
}
