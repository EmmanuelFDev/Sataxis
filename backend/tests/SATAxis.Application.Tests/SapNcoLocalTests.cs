using SATAxis.Infrastructure.Services.Sap;
using System.Diagnostics;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapNcoLocalTests
{
    private static string HelperPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        var configuration = TestAssemblyConfiguration.BuildConfiguration;
        return Path.Combine(directory!.FullName, "backend", "src", "SATAxis.Sap.Bridge", "bin", configuration, "net48", "SATAxis.Sap.Bridge.exe");
    }

    [SapNcoLocalFact]
    [Trait("Category", "SapNcoLocal")]
    public async Task Net8ClientLoadsOfficialNcoInNetFrameworkWithoutConnectingToSap()
    {
        var client = new SapRoleClient(HelperPath(), Environment.GetEnvironmentVariable("SATAXIS_SAP_TEST_NCO_DIRECTORY"));
        var result = await client.ProbeAsync();
        Assert.True(result.Success, result.Message + " " + result.TechnicalErrorType);
        Assert.True(result.NcoLoaded);
        Assert.False(result.ConnectionVerified);
        Assert.False(string.IsNullOrWhiteSpace(result.NcoVersion));
        Assert.Empty(result.Roles);
    }

    [SapNcoLocalFact]
    [Trait("Category", "SapNcoLocal")]
    public async Task MissingPackageIsNotClassifiedAsAuthenticationFailure()
    {
        var result = await new SapRoleClient(HelperPath(), Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).ProbeAsync();
        Assert.False(result.Success);
        Assert.Equal("DependencyUnavailable", result.ErrorCode);
        Assert.False(result.ConnectionVerified);
        Assert.False(string.IsNullOrWhiteSpace(result.TechnicalErrorType));
    }

    [SapNcoLocalFact]
    [Trait("Category", "SapNcoLocal")]
    public async Task ActualHelperRejectsUnsupportedOperationBeforeLoadingNco()
    {
        var start = new ProcessStartInfo(HelperPath())
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment.Remove(SapBridgeProtocol.NcoDirectoryEnvironmentVariable);
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var request = new SapBridgeRequest { RequestId = Guid.NewGuid().ToString("N"), Operation = "Grant" };
            await SapBridgeProtocol.WriteAsync(process.StandardInput.BaseStream, request, deadline.Token);
            process.StandardInput.Close();
            var response = await SapBridgeProtocol.ReadAsync<SapBridgeResponse>(process.StandardOutput.BaseStream, deadline.Token).WaitAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            Assert.Equal("InvalidRequest", response.ErrorCode);
            Assert.Equal(request.RequestId, response.RequestId);
            Assert.False(response.NcoLoaded);
            Assert.False(response.ConnectionVerified);
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }
}
