using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    private const string WorkerPeerVariable = "SATAXIS_SQL_TEST_WORKER_PIPE";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TwoWorkerProcessesReleaseOnlyTheirOwnVerifiedSapDestination()
    {
        if (Environment.GetEnvironmentVariable(WorkerPeerVariable) is not string pipeName)
        {
            await AssertIndependentDestinationsAsync(separateWorkers: true, separateProcesses: true);
            return;
        }

        // VSTest carga en otro proceso el mismo Worker y el mismo adaptador de prueba.
        // El hijo no crea, migra ni elimina bases y no recibe cadenas de conexión.
        Assert.True(Guid.TryParseExact(pipeName, "N", out _));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var ct = timeout.Token;
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(ct);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        await using var fixture = PartialUpdateSqlFixture.OpenWorkerPeer((await reader.ReadLineAsync(ct))!);
        await using (var warm = fixture.CreateContext())
            await new ExecutionQueueService(warm).GetSettingsAsync(ct);
        await using var services = IsolatedServices(fixture);
        using var worker = new ExecutionQueueWorker(services, NullLogger<ExecutionQueueWorker>.Instance);
        await worker.StartAsync(ct);
        try
        {
            await writer.WriteLineAsync(Environment.ProcessId.ToString());
            Assert.Equal("stop", await reader.ReadLineAsync(ct));
        }
        finally { await worker.StopAsync(ct); }
    }

    private sealed class WorkerPeer(Process process, NamedPipeServerStream pipe, StreamWriter writer) : IAsyncDisposable
    {
        internal static async Task<WorkerPeer> StartAsync(string database, CancellationToken ct)
        {
            var name = Guid.NewGuid().ToString("N");
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            var test = typeof(AccessRemediationCompletionSqlTests);
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(test.Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={test.FullName}.{nameof(TwoWorkerProcessesReleaseOnlyTheirOwnVerifiedSapDestination)}");
            start.Environment[WorkerPeerVariable] = name;
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var process = new Process { StartInfo = start };
            var started = false;
            try
            {
                started = process.Start();
                Assert.True(started);
                var connected = pipe.WaitForConnectionAsync(ct);
                if (await Task.WhenAny(connected, process.WaitForExitAsync(ct)) != connected)
                    throw new InvalidOperationException("El segundo proceso de prueba terminó antes de enlazar su Worker.");
                await connected;
                var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                await writer.WriteLineAsync(database);
                using var reader = new StreamReader(pipe, leaveOpen: true);
                Assert.True(int.TryParse(await reader.ReadLineAsync(ct), out var pid));
                Assert.NotEqual(Environment.ProcessId, pid);
                return new WorkerPeer(process, pipe, writer);
            }
            catch
            {
                pipe.Dispose();
                if (started && !process.HasExited) process.Kill(entireProcessTree: true);
                process.Dispose();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await writer.WriteLineAsync("stop");
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(0, process.ExitCode);
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                process.Dispose();
                writer.Dispose();
                pipe.Dispose();
            }
        }
    }
}
