using System.DirectoryServices.Protocols;
using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExternalPermissionProcessExecutionTests
{
    private static readonly Dictionary<string, string> Payload = new(StringComparer.OrdinalIgnoreCase)
    {
        ["username"] = "usuario de prueba",
        ["applicationCode"] = "APP_PRUEBA",
        ["password"] = "secreto-que-no-debe-salir"
    };

    [Fact]
    public async Task PowerShellRequiresVerifiedTrueOnlyForVerifyAndRemovesSecretsFromInput()
    {
        var actionScript = """
            $inputData = $env:SATAXIS_OPERATION_INPUT | ConvertFrom-Json
            @{ status = 'Succeeded'; message = "username=$($inputData.username);applicationCode=$($inputData.applicationCode);secret=$($null -ne $inputData.password)" } | ConvertTo-Json -Compress
            """;
        var verifyScript = """
            $inputData = $env:SATAXIS_OPERATION_INPUT | ConvertFrom-Json
            @{ status = 'Succeeded'; verified = $true; message = "username=$($inputData.username);secret=$($null -ne $inputData.password)" } | ConvertTo-Json -Compress
            """;

        var action = await AccessImpactService.ExecutePowerShellAsync(
            actionScript, 10, Payload, requireVerifiedFlag: false, CancellationToken.None);
        var incompleteVerification = await AccessImpactService.ExecutePowerShellAsync(
            actionScript, 10, Payload, requireVerifiedFlag: true, CancellationToken.None);
        var confirmedVerification = await AccessImpactService.ExecutePowerShellAsync(
            verifyScript, 10, Payload, requireVerifiedFlag: true, CancellationToken.None);

        Assert.True(action.Verified, action.Error);
        Assert.Contains("applicationCode=APP_PRUEBA", action.Message, StringComparison.Ordinal);
        Assert.Contains("secret=False", action.Message, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"Succeeded\"", action.StructuredOutputJson, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto-que-no-debe-salir", action.StructuredOutputJson, StringComparison.Ordinal);
        Assert.False(incompleteVerification.Verified);
        Assert.Contains("verified=true", incompleteVerification.Error, StringComparison.Ordinal);
        Assert.True(confirmedVerification.Verified, confirmedVerification.Error);
        Assert.Contains("username=usuario de prueba", confirmedVerification.Message, StringComparison.Ordinal);
        Assert.Contains("secret=False", confirmedVerification.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandLineUsesStructuredInputEscapedArgumentsAndVerifiedTrue()
    {
        var adapter = ResolveAdapterPath();
        var specialArgument = "valor con espacios y \"comillas\"";
        var action = await AccessImpactService.ExecuteCommandLineAsync(
            BuildDefinition(adapter, "success", specialArgument),
            10,
            Payload,
            requireVerifiedFlag: false,
            CancellationToken.None);
        var incompleteVerification = await AccessImpactService.ExecuteCommandLineAsync(
            BuildDefinition(adapter, "success"),
            10,
            Payload,
            requireVerifiedFlag: true,
            CancellationToken.None);
        var confirmedVerification = await AccessImpactService.ExecuteCommandLineAsync(
            BuildDefinition(adapter, "verify-true"),
            10,
            Payload,
            requireVerifiedFlag: true,
            CancellationToken.None);

        Assert.True(action.Verified, action.Error);
        Assert.Contains($"argument={specialArgument}", action.Message, StringComparison.Ordinal);
        Assert.Contains("applicationCode=APP_PRUEBA", action.Message, StringComparison.Ordinal);
        Assert.Contains("secret=False", action.Message, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"Succeeded\"", action.StructuredOutputJson, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto-que-no-debe-salir", action.StructuredOutputJson, StringComparison.Ordinal);
        Assert.False(incompleteVerification.Verified);
        Assert.Contains("verified=true", incompleteVerification.Error, StringComparison.Ordinal);
        Assert.True(confirmedVerification.Verified, confirmedVerification.Error);
        Assert.Contains("username=usuario de prueba", confirmedVerification.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandLineReportsExitCodeAndTerminatesTimedOutProcess()
    {
        var adapter = ResolveAdapterPath();
        var failed = await AccessImpactService.ExecuteCommandLineAsync(
            BuildDefinition(adapter, "fail"),
            10,
            Payload,
            requireVerifiedFlag: false,
            CancellationToken.None);
        var timedOut = await AccessImpactService.ExecuteCommandLineAsync(
            BuildDefinition(adapter, "sleep", "7000"),
            5,
            Payload,
            requireVerifiedFlag: false,
            CancellationToken.None);

        Assert.False(failed.Verified);
        Assert.False(failed.Retryable);
        Assert.Contains("código 7", failed.Error, StringComparison.Ordinal);
        Assert.Contains("fallo controlado", failed.Error, StringComparison.Ordinal);
        Assert.False(timedOut.Verified);
        Assert.True(timedOut.Retryable);
        Assert.Contains("tiempo máximo", timedOut.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cancelado", timedOut.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PowerShellAndCommandLineQueriesReturnTheTypedPreviousPermissionState()
    {
        var powerShellPayload = new Dictionary<string, string>(Payload, StringComparer.OrdinalIgnoreCase);
        var commandLinePayload = new Dictionary<string, string>(Payload, StringComparer.OrdinalIgnoreCase);
        var powerShell = await AccessImpactService.ExecutePowerShellAsync(
            "@{ status = 'Succeeded'; permissionPresent = $false; message = 'consultado' } | ConvertTo-Json -Compress",
            10,
            powerShellPayload,
            requireVerifiedFlag: false,
            CancellationToken.None);
        var commandLine = await AccessImpactService.ExecuteCommandLineAsync(
            BuildDefinition(ResolveAdapterPath(), "query-present"),
            10,
            commandLinePayload,
            requireVerifiedFlag: false,
            CancellationToken.None);

        Assert.True(AccessImpactService.TryApplyPreviousPermissionState(
            powerShellPayload, powerShell.StructuredOutputJson, out var powerShellError), powerShellError);
        Assert.True(AccessImpactService.TryApplyPreviousPermissionState(
            commandLinePayload, commandLine.StructuredOutputJson, out var commandLineError), commandLineError);
        Assert.Equal("Absent", powerShellPayload["previousStatus"]);
        Assert.Equal("Absent", powerShellPayload["previousPermissionState"]);
        Assert.Equal("Present", commandLinePayload["previousStatus"]);
        Assert.Equal("Present", commandLinePayload["previousPermissionState"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"permissionPresent\":\"true\"}")]
    public void PreviousPermissionStateRejectsMissingOrUntypedQueryOutput(string output)
    {
        var payload = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var accepted = AccessImpactService.TryApplyPreviousPermissionState(payload, output, out var error);

        Assert.False(accepted);
        Assert.NotEmpty(error);
        Assert.False(payload.ContainsKey("previousStatus"));
    }

    [Theory]
    [InlineData("{\"permissionPresent\":true}", true)]
    [InlineData("{\"permissionPresent\":false}", false)]
    [InlineData("{\"isDirectMember\":true}", true)]
    [InlineData("{\"isDirectMember\":false}", false)]
    public void PlatformSynchronizationReadsTypedObservedPermissionState(
        string output,
        bool expected
    )
    {
        var accepted = AccessImpactService.TryReadObservedPermissionState(
            output, out var permissionPresent, out var error);

        Assert.True(accepted, error);
        Assert.Equal(expected, permissionPresent);
    }

    [Theory]
    [InlineData("Present", "{\"permissionPresent\":true}", true)]
    [InlineData("Absent", "{\"permissionPresent\":false}", true)]
    [InlineData("Present", "{\"permissionPresent\":false}", false)]
    [InlineData("Absent", "{\"permissionPresent\":true}", false)]
    [InlineData("Unknown", "{\"permissionPresent\":false}", false)]
    [InlineData("Absent", "{}", false)]
    public void RollbackVerificationComparesAQueryWithThePreviousTypedState(
        string previousState,
        string queryOutput,
        bool expected
    )
    {
        var confirmed = AccessImpactService.TryConfirmExpectedPermissionState(
            previousState, queryOutput, out var error);

        Assert.Equal(expected, confirmed);
        if (expected) Assert.Empty(error);
        else Assert.NotEmpty(error);
    }

    [Fact]
    public void RoleAndPermissionRollbackUseQueryInsteadOfTheOriginalVerifier()
    {
        var service = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs"));

        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(
            service,
            "queryCommand,\\s*\"RollbackVerification\"").Count);
        Assert.DoesNotMatch(
            "verificationCommand,\\s*\"RollbackVerification\"",
            service);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(
            service,
            "TryConfirmExpectedPermissionState\\(\\s*payload.GetValueOrDefault\\(\"previousPermissionState\"\\) \\?\\? \"Unknown\"").Count);
    }

    [Theory]
    [InlineData(TechnicalPermissionIdempotencyModes.None)]
    [InlineData("")]
    [InlineData("Legacy")]
    public async Task RetryLoopDoesNotRepeatWithoutExecutorIdempotency(string idempotencyMode)
    {
        var attempts = 0;
        var result = await AccessImpactService.ExecuteWithRetryAsync(
            _ =>
            {
                attempts++;
                return Task.FromResult(AccessImpactService.PlatformExecutionResult.Failed("fallo controlado"));
            },
            configuredMaxRetries: 5,
            idempotencyMode,
            execute: true,
            dryRun: false,
            CancellationToken.None);

        Assert.Equal(1, attempts);
        Assert.False(result.Verified);
    }

    [Fact]
    public async Task RetryLoopStopsAfterSuccessOrTheConfiguredAdditionalAttempts()
    {
        var attemptsUntilSuccess = 0;
        var succeeded = await AccessImpactService.ExecuteWithRetryAsync(
            _ =>
            {
                attemptsUntilSuccess++;
                return Task.FromResult(attemptsUntilSuccess == 2
                    ? AccessImpactService.PlatformExecutionResult.Success("confirmado")
                    : AccessImpactService.PlatformExecutionResult.Failed("transitorio") with { Retryable = true });
            },
            configuredMaxRetries: 5,
            TechnicalPermissionIdempotencyModes.Executor,
            execute: true,
            dryRun: false,
            CancellationToken.None);

        var exhaustedAttempts = 0;
        var exhausted = await AccessImpactService.ExecuteWithRetryAsync(
            _ =>
            {
                exhaustedAttempts++;
                return Task.FromResult(AccessImpactService.PlatformExecutionResult.Failed("persistente") with { Retryable = true });
            },
            configuredMaxRetries: 2,
            TechnicalPermissionIdempotencyModes.Executor,
            execute: true,
            dryRun: false,
            CancellationToken.None);

        Assert.True(succeeded.Verified);
        Assert.Equal(2, attemptsUntilSuccess);
        Assert.False(exhausted.Verified);
        Assert.Equal(3, exhaustedAttempts);
    }

    [Fact]
    public void PlatformFailuresDoNotExposeNativeOrSensitiveExceptionMessages()
    {
        const string nativeDetail = "The object does not exist. password=secreto-que-no-debe-salir";

        var directoryMessage = AccessImpactService.BuildSafePlatformExecutionFailureMessage(
            "AD_PRUEBA",
            new DirectoryOperationException(nativeDetail));
        var unexpectedMessage = AccessImpactService.BuildSafePlatformExecutionFailureMessage(
            "CONECTOR_PRUEBA",
            new InvalidOperationException(nativeDetail));

        Assert.Contains("no pudo resolver el objeto solicitado", directoryMessage, StringComparison.Ordinal);
        Assert.Contains("Revise su configuración", unexpectedMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(nativeDetail, directoryMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(nativeDetail, unexpectedMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto-que-no-debe-salir", directoryMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto-que-no-debe-salir", unexpectedMessage, StringComparison.Ordinal);
    }

    private static string BuildDefinition(
        string executable,
        params string[] arguments
    )
    {
        return JsonSerializer.Serialize(new
        {
            executable,
            arguments,
            workingDirectory = Path.GetDirectoryName(executable),
            successExitCodes = new[] { 0 }
        });
    }

    private static string ResolveAdapterPath()
    {
        var root = FindRepositoryRoot();
        var configuration = TestAssemblyConfiguration.BuildConfiguration;
        var paths = new[] { configuration, "Debug", "Release" }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(candidate => Path.Combine(
                root,
                "backend",
                "tests",
                "SATAxis.ExternalProcessTestAdapter",
                "bin",
                candidate,
                "net8.0",
                "SATAxis.ExternalProcessTestAdapter.exe"))
            .ToArray();
        var path = paths.FirstOrDefault(File.Exists);
        Assert.False(string.IsNullOrWhiteSpace(path),
            $"No se encontró el adaptador de prueba CommandLine. Rutas verificadas: {string.Join(", ", paths)}");
        return path!;
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "build.ps1"))) return current.FullName;
            current = current.Parent;
        }
        throw new InvalidOperationException("No se encontró la raíz del repositorio SATAxis.");
    }
}
