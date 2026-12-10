using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleClientTests
{
    [Fact]
    public void WorkerAndContractDoNotReferenceOrLoadProviderAssemblies()
    {
        Assert.DoesNotContain(typeof(SapRoleClient).Assembly.GetReferencedAssemblies(), assembly => assembly.Name!.StartsWith("sapnco", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(SapBridgeRequest).Assembly.GetReferencedAssemblies(), assembly => assembly.Name!.StartsWith("sapnco", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name!.StartsWith("sapnco", StringComparison.OrdinalIgnoreCase));
    }

    internal static string AdapterPath
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
            var configuration = TestAssemblyConfiguration.BuildConfiguration;
            var path = Path.Combine(directory!.FullName, "backend", "tests", "SATAxis.ExternalProcessTestAdapter", "bin", configuration, "net8.0", "SATAxis.ExternalProcessTestAdapter.exe");
            Assert.True(File.Exists(path), "Debe compilarse el auxiliar de pruebas de procesos.");
            return path;
        }
    }

    internal static Dictionary<string, string> Configuration(string host = "inspect") => new()
    {
        ["host"] = host, ["systemNumber"] = "00", ["client"] = "001", ["language"] = "ES",
        ["username"] = "TECNICO", ["password"] = "Clave ficticia ñ con espacios"
    };

    private static SapRoleClient Client(TimeSpan? timeout = null) => new(AdapterPath, Path.GetTempPath(), timeout);

    [Fact]
    public async Task SendsCredentialsOnlyThroughPipeAndPreservesLeadingZeros()
    {
        Environment.SetEnvironmentVariable("SATAXIS_TEST_PARENT_SECRET", "secreto ficticio del padre");
        try
        {
            var result = await Client().TestConnectionAsync(Configuration());
            Assert.True(result.Success, result.Message);
            Assert.True(result.ConnectionVerified);
        }
        finally { Environment.SetEnvironmentVariable("SATAXIS_TEST_PARENT_SECRET", null); }
    }

    [Theory]
    [InlineData("inspect", "3.0.2.0")]
    [InlineData("newpackage", "3.1.8.0")]
    public async Task NcoVersionDoesNotChangeWorkerContract(string host, string version)
    {
        var result = await Client().TestConnectionAsync(Configuration(host));
        Assert.True(result.Success);
        Assert.Equal(version, result.NcoVersion);
    }

    [Fact]
    public async Task ReadsRolesAndPreservesSapValidity()
    {
        var result = await Client().ReadUserRolesAsync(Configuration(), "USUARIO");
        Assert.True(result.Success);
        Assert.Equal("USUARIO", result.AccountName);
        var role = Assert.Single(result.Roles);
        Assert.Equal("Z_ROL", role.RoleName);
        Assert.Equal("20260101", role.ValidFrom);
        Assert.Equal("99991231", role.ValidTo);
        Assert.Equal("", role.OriginFlag);
    }

    [Fact]
    public async Task PreservesOriginFlagAndRejectsMalformedRoleDates()
    {
        var indirect = await Client().ReadUserRolesAsync(Configuration("indirect"), "USUARIO");
        Assert.True(indirect.Success); Assert.Equal("X", Assert.Single(indirect.Roles).OriginFlag);
        var invalid = await Client().ReadUserRolesAsync(Configuration("invaliddate"), "USUARIO");
        Assert.False(invalid.Success); Assert.Empty(invalid.Roles);
    }

    [Fact]
    public async Task PreviewIncludesAccountsWithoutRolesAndDoesNotInventFullInventory()
    {
        var result = await Client().PreviewUserRolesAsync(Configuration(), 2);
        Assert.True(result.Success); Assert.Equal(2, result.Accounts.Length); Assert.Empty(result.Roles);
        Assert.Empty(result.Accounts[0].Roles); Assert.Equal("X", Assert.Single(result.Accounts[1].Roles).OriginFlag);
        Assert.Single((await Client().PreviewUserRolesAsync(Configuration(), 1)).Accounts);
    }

    [Theory]
    [InlineData("previewoverflow")]
    [InlineData("previewduplicate")]
    [InlineData("previewfailure")]
    [InlineData("previewbadrole")]
    public async Task RejectsUnboundedPartialOrInconsistentPreview(string mode)
    {
        var result = await Client().PreviewUserRolesAsync(Configuration(mode), 2);
        Assert.False(result.Success); Assert.Empty(result.Accounts); Assert.Empty(result.Roles);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task RejectsInvalidPreviewLimitBeforeStartingProcess(int limit)
        => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Client().PreviewUserRolesAsync(Configuration(), limit));

    [Theory]
    [InlineData("LoadBalanced")]
    [InlineData(" LoadBalanced ")]
    public async Task BalancedDestinationUsesSidWithoutAnInstanceNumber(string mode)
    {
        var configuration = Configuration();
        configuration.Remove("host"); configuration.Remove("systemNumber");
        configuration["sapConnectionMode"] = mode;
        configuration["sapMessageServer"] = " balanceado "; configuration["sapSystemId"] = " r01 "; configuration["sapLogonGroup"] = "PUBLIC";
        configuration["language"] = " es ";
        Assert.Equal("ES", SapRoleClient.CreateSettings(configuration).Language);
        Assert.True((await Client().TestConnectionAsync(configuration)).Success);
    }

    [Theory]
    [InlineData(" 3600 ", "3600")]
    [InlineData(" sapmsR01 ", "sapmsR01")]
    public async Task BalancedMessageServiceSurvivesTheProcessBoundary(string service, string expected)
    {
        var configuration = Configuration();
        configuration.Remove("host"); configuration.Remove("systemNumber");
        configuration["sapConnectionMode"] = "LoadBalanced";
        configuration["sapMessageServer"] = "balanceado-servicio"; configuration["sapSystemId"] = "R01";
        configuration["sapLogonGroup"] = "PUBLIC"; configuration["sapMessageServerService"] = service;
        Assert.Equal(expected, SapRoleClient.CreateSettings(configuration).MessageServerService);
        Assert.True((await Client().TestConnectionAsync(configuration)).Success);
    }

    [Fact]
    public async Task ProbeDoesNotClaimASapConnection()
    {
        var result = await Client().ProbeAsync();
        Assert.True(result.Success);
        Assert.True(result.NcoLoaded);
        Assert.False(result.ConnectionVerified);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("correlation")]
    [InlineData("operation")]
    [InlineData("unverified")]
    [InlineData("warning")]
    [InlineData("broken")]
    [InlineData("exit")]
    [InlineData("trailing")]
    [InlineData("stderr")]
    public async Task InvalidOrIncompleteRepliesNeverBecomeEvidence(string host)
    {
        var result = await Client().TestConnectionAsync(Configuration(host));
        Assert.False(result.Success);
        Assert.False(result.ConnectionVerified);
        Assert.Empty(result.Roles);
        Assert.DoesNotContain("Clave", result.Message);
    }

    [Fact]
    public async Task TimeoutTerminatesProcessAndNextRequestCanRun()
    {
        var result = await Client(TimeSpan.FromMilliseconds(500)).TestConnectionAsync(Configuration("wait"));
        Assert.Equal("Timeout", result.ErrorCode);
        Assert.True((await Client().ProbeAsync()).Success);
    }

    [Fact]
    public async Task CallerCancellationIsNotReportedAsAuthenticationFailure()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client().TestConnectionAsync(Configuration("wait"), cancellation.Token));
        Assert.True((await Client().ProbeAsync()).Success);
    }

    [Fact]
    public async Task SanitizesSecretAndPreservesAuthenticationCategory()
    {
        var redacted = await Client().TestConnectionAsync(Configuration("secret"));
        Assert.DoesNotContain("Clave ficticia", redacted.Message);
        var rejected = await Client().TestConnectionAsync(Configuration("reject"));
        Assert.False(rejected.Success);
        Assert.Equal("AuthenticationRejected", rejected.ErrorCode);
    }

    [Fact]
    public async Task RejectsWritesWithoutStartingAProcess()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Client().SendAsync(new() { Operation = "Grant" }, CancellationToken.None));
    }

    [Fact]
    public async Task ProtocolRejectsOversizedAndTruncatedFrames()
    {
        using var oversized = new MemoryStream([255, 255, 255, 127]);
        await Assert.ThrowsAsync<InvalidDataException>(() => SapBridgeProtocol.ReadAsync<SapBridgeResponse>(oversized));
        using var truncated = new MemoryStream([20, 0, 0, 0, 123]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => SapBridgeProtocol.ReadAsync<SapBridgeResponse>(truncated));
    }
}
