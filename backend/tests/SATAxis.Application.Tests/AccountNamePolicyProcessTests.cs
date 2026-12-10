using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Worker;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountNamePolicyProcessTests
{
    [Fact]
    public async Task IsolatedWorkerEvaluatesSeveralBatchesWithoutStartingServices()
    {
        await using var process = await StartAsync();
        var pattern = Pattern("{{lEFT(firstNAME,1)}}{{LASTNAME}}");
        var first = Assert.Single(await process.EvaluateAsync(new([pattern], ["jperez", "otro"])));
        Assert.Null(first.ErrorCode);
        Assert.Equal([0], first.MatchingAccountIndices);
        var second = Assert.Single(await process.EvaluateAsync(new([pattern], ["otro", "JPEREZ"])));
        Assert.Null(second.ErrorCode);
        Assert.Equal([1], second.MatchingAccountIndices);
    }

    [Fact]
    public async Task InvalidRegexIsReportedSeparatelyFromNoMatch()
    {
        await using var process = await StartAsync();
        var results = await process.EvaluateAsync(new(
            [Pattern("{{Regex(\"[\")}}{{LastName}}"), Pattern("{{LastName}}")], ["otro"]));
        Assert.Equal("InvalidPattern", results[0].ErrorCode);
        Assert.NotNull(results[0].Error);
        Assert.Null(results[1].ErrorCode);
        Assert.Empty(results[1].MatchingAccountIndices);
    }

    [Fact]
    public async Task NativeRegexTimeoutDoesNotBecomeNoMatchOrPreventIndependentPattern()
    {
        await using var process = await StartAsync();
        var results = await process.EvaluateAsync(new(
            [Pattern("{{Regex(\"(a+)+\")}}{{LastName}}"), Pattern("{{LastName}}")], [new string('a', 2000) + "!"]));
        Assert.Equal("EvaluationTimeout", results[0].ErrorCode);
        Assert.Null(results[1].ErrorCode);
    }

    [Fact]
    public async Task TotalDeadlineTerminatesProcessAndAnotherSessionStillWorks()
    {
        await using (var process = await StartAsync())
        {
            var error = await Assert.ThrowsAsync<AccountNamePolicyException>(() => process.EvaluateAsync(
                new([Pattern("{{LastName}}")], ["Perez"]), deadline: TimeSpan.FromTicks(1)));
            Assert.Contains("fue terminado", error.Message);
        }
        await using var replacement = await StartAsync();
        var result = Assert.Single(await replacement.EvaluateAsync(new([Pattern("{{LastName}}")], ["Perez"])));
        Assert.Equal([0], result.MatchingAccountIndices);
    }

    [Fact]
    public async Task CancellationIsPropagatedAndDisposalReleasesTheProcessSlot()
    {
        using var cancellation = new CancellationTokenSource();
        await using (var process = await StartAsync())
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.EvaluateAsync(
                new([Pattern("{{LastName}}")], ["Perez"]), cancellation.Token));
        }
        await using var replacement = await StartAsync();
        Assert.Null(Assert.Single(await replacement.EvaluateAsync(new([Pattern("{{LastName}}")], []))).ErrorCode);
    }

    private static Task<AccountNamePolicyProcess> StartAsync()
        => AccountNamePolicyProcess.StartAsync(entryAssemblyPath: typeof(ExecutionQueueWorker).Assembly.Location);

    private static AccountNamePattern Pattern(string expression)
        => AccountNamePolicyTemplate.Parse(new(expression)).Bind(new Dictionary<string, string?>
        { ["FirstName"] = "Juan", ["LastName"] = "Perez" });
}
