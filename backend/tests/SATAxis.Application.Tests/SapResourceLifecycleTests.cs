using System.Diagnostics;
using System.Text.Json;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class SapResourceLifecycleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("lifecyclesuccess", true)]
    [InlineData("lifecycleexit", false)]
    [InlineData("lifecyclestderr", false)]
    [InlineData("lifecycletruncated", false)]
    [InlineData("lifecyclewait", false)]
    [InlineData("lifecycleafterresponse", false)]
    public async Task EveryExitClosesTheChildTreeAndReleasesTheSlot(string mode, bool success)
    {
        using var marker = new ProcessMarker();
        var configuration = SapRoleClientTests.Configuration(mode); configuration["username"] = marker.Id;
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath(), TimeSpan.FromSeconds(3));
        var operation = client.TestConnectionAsync(configuration);
        await marker.WaitAsync();
        Assert.Equal(success, (await operation).Success);
        await marker.AssertExitedAsync();
        Assert.True((await client.ProbeAsync()).Success);
    }

    [Fact]
    public async Task CancellationClosesTheTreeAndScrubsTheRequest()
    {
        using var marker = new ProcessMarker(); using var cancel = new CancellationTokenSource();
        var request = Request("lifecyclewait"); request.Connection!.Username = marker.Id;
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var active = client.SendAsync(request, cancel.Token);
        await marker.WaitAsync(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        Assert.Empty(request.Connection.Password);
        await marker.AssertExitedAsync();
        Assert.True((await client.ProbeAsync()).Success);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("unsupported")]
    [InlineData("missing")]
    [InlineData("relative")]
    public async Task EarlyExitAlsoScrubsTheRequest(string mode)
    {
        var request = Request("inspect");
        if (mode == "unsupported") request.Operation = "Grant";
        var client = new SapRoleClient(mode == "missing" ? Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe") : SapRoleClientTests.AdapterPath,
            mode == "relative" ? "relativa" : Path.GetTempPath());
        try { await client.SendAsync(request, new CancellationToken(mode == "cancelled")); }
        catch (Exception error) when (error is ArgumentException or OperationCanceledException) { }
        Assert.Empty(request.Connection!.Password);
    }

    [Fact]
    public async Task AbruptParentDeathClosesItsJobWithoutExecutingFinally()
    {
        using var marker = new ProcessMarker();
        var start = new ProcessStartInfo(SapRoleClientTests.AdapterPath) { UseShellExecute = false, CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("sapjobparent"); start.ArgumentList.Add(marker.Id);
        using var parent = Process.Start(start)!;
        try
        {
            await marker.WaitAsync();
            parent.Kill(entireProcessTree: false);
            Assert.True(parent.WaitForExit(5000));
            await marker.AssertExitedAsync();
        }
        finally { if (!parent.HasExited) { parent.Kill(true); Assert.True(parent.WaitForExit(5000)); } }
    }

    private static SapBridgeRequest Request(string mode) => new() { Operation = SapBridgeProtocol.TestConnection,
        Connection = SapRoleClient.CreateSettings(SapRoleClientTests.Configuration(mode)) };

    [Fact]
    public async Task CancellationWhileWaitingForSlotDoesNotReleaseAnotherOwnersSlot()
    {
        using var first = new ProcessMarker(); using var second = new ProcessMarker();
        using var owners = new CancellationTokenSource(); using var queued = new CancellationTokenSource();
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var firstRequest = Request("lifecyclewait"); firstRequest.Connection!.Username = first.Id;
        var secondRequest = Request("lifecyclewait"); secondRequest.Connection!.Username = second.Id;
        var a = client.SendAsync(firstRequest, owners.Token); var b = client.SendAsync(secondRequest, owners.Token);
        try
        {
            await Task.WhenAll(first.WaitAsync(), second.WaitAsync());
            var waitingRequest = Request("inspect");
            var waiting = client.SendAsync(waitingRequest, queued.Token); queued.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            Assert.Empty(waitingRequest.Connection!.Password);
            var blocked = await new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath(), TimeSpan.FromMilliseconds(150)).ProbeAsync();
            Assert.Equal("Timeout", blocked.ErrorCode);
        }
        finally
        {
            owners.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b);
        }
        await first.AssertExitedAsync(); await second.AssertExitedAsync();
        var probes = await Task.WhenAll(client.ProbeAsync(), client.ProbeAsync());
        Assert.All(probes, probe => Assert.True(probe.Success));
    }

    [Fact]
    public async Task ApiAndWorkerCanShareAnExecutableWithoutSharingProcessLifetimes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisSharedBridge_" + Guid.NewGuid().ToString("N"), "shared", "SapBridge");
        Directory.CreateDirectory(directory);
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(SapRoleClientTests.AdapterPath)!))
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        var executable = Path.Combine(directory, Path.GetFileName(SapRoleClientTests.AdapterPath));
        using var apiMarker = new ProcessMarker();
        using var workerMarker = new ProcessMarker();
        using var apiCancellation = new CancellationTokenSource();
        using var workerCancellation = new CancellationTokenSource();
        var api = new SapRoleClient(executable, Path.GetTempPath());
        var worker = new SapRoleClient(executable, Path.GetTempPath());
        var apiRequest = Request("lifecyclewait"); apiRequest.Connection!.Username = apiMarker.Id;
        var workerRequest = Request("lifecyclewait"); workerRequest.Connection!.Username = workerMarker.Id;
        var apiCall = api.SendAsync(apiRequest, apiCancellation.Token);
        var workerCall = worker.SendAsync(workerRequest, workerCancellation.Token);
        try
        {
            await Task.WhenAll(apiMarker.WaitAsync(), workerMarker.WaitAsync());
            apiCancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apiCall);
            await apiMarker.AssertExitedAsync();
            workerMarker.AssertRunning();
            Assert.False(workerCall.IsCompleted);
            Assert.True((await api.ProbeAsync()).Success);
        }
        finally
        {
            apiCancellation.Cancel(); workerCancellation.Cancel();
            try { await Task.WhenAll(apiCall, workerCall); }
            catch (OperationCanceledException) { }
            await apiMarker.AssertExitedAsync(); await workerMarker.AssertExitedAsync();
            Directory.Delete(Directory.GetParent(directory)!.Parent!.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task RepeatedCallsDoNotAccumulateProcessPipeOrJobHandles()
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        using var current = Process.GetCurrentProcess();
        var counts = new List<int>();
        for (var batch = 0; batch < 3; batch++)
        {
            for (var call = 0; call < 20; call++) Assert.True((await client.ProbeAsync()).Success);
            current.Refresh(); counts.Add(current.HandleCount);
        }
        // Primera tanda calienta el runtime. Sin forzar GC ni finalizadores para esconder handles sin Dispose.
        output.WriteLine("Handles tras cada tanda: " + string.Join(", ", counts));
        Assert.True(counts[2] <= counts[0] + 8, "Handles tras cada tanda: " + string.Join(", ", counts));
    }

    private sealed class ProcessMarker : IDisposable
    {
        internal string Id { get; } = Guid.NewGuid().ToString("N");
        private string PathName => Path.Combine(Path.GetTempPath(), "SATAxisSapResources_" + Id + ".json");
        private readonly List<Process> processes = [];

        internal async Task WaitAsync()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(PathName)) await Task.Delay(20, deadline.Token);
            int[] ids;
            while (true)
            {
                try { ids = JsonSerializer.Deserialize<int[]>(await File.ReadAllTextAsync(PathName, deadline.Token))!; break; }
                catch (Exception error) when (error is IOException or JsonException) { await Task.Delay(20, deadline.Token); }
            }
            foreach (var id in ids)
            {
                try { processes.Add(Process.GetProcessById(id)); }
                catch (ArgumentException) { /* Ya terminó entre publicar el marcador y leerlo. */ }
            }
        }

        internal Task AssertExitedAsync()
        {
            foreach (var process in processes)
            {
                Assert.True(process.WaitForExit(5000));
                Assert.True(process.HasExited);
            }
            return Task.CompletedTask;
        }

        internal void AssertRunning() => Assert.All(processes, process => Assert.False(process.HasExited));

        public void Dispose()
        {
            foreach (var process in processes)
            {
                if (!process.HasExited) { process.Kill(true); process.WaitForExit(5000); }
                process.Dispose();
            }
            File.Delete(PathName);
        }
    }
}
