using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PlatformExecutionEvidenceTests
{
    [Fact]
    public async Task EachAttemptIsTimedAndRecordedBeforeTheNextAttempt()
    {
        var records = new List<AccessImpactService.PlatformExecutionResult>();
        var calls = 0;
        var before = DateTimeOffset.UtcNow;
        var result = await AccessImpactService.ExecuteWithRetryAsync(async _ =>
        {
            Assert.Equal(calls, records.Count);
            calls++;
            await Task.Delay(20);
            return calls == 2
                ? AccessImpactService.PlatformExecutionResult.Success("confirmado")
                : AccessImpactService.PlatformExecutionResult.Failed("fallo transitorio") with { Retryable = true };
        }, 3, TechnicalPermissionIdempotencyModes.Executor, true, false, CancellationToken.None,
        (attempt, _) => { records.Add(attempt); return Task.CompletedTask; });

        Assert.Equal(2, records.Count);
        Assert.False(records[0].Verified);
        Assert.True(records[1].Verified);
        Assert.True(result.EvidenceRecorded);
        for (var i = 0; i < records.Count; i++)
        {
            Assert.Equal(i + 1, records[i].OperationAttempt);
            Assert.InRange(records[i].StartedAt, before, DateTimeOffset.UtcNow);
            Assert.True(records[i].FinishedAt > records[i].StartedAt);
        }
        Assert.True(records[1].StartedAt > records[0].FinishedAt);
    }

    [Fact]
    public async Task AnUnexpectedExceptionIsRecordedAndRethrownWithoutRetry()
    {
        var original = new InvalidOperationException("fallo controlado");
        AccessImpactService.PlatformExecutionResult? evidence = null;
        var calls = 0;
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AccessImpactService.ExecuteWithRetryAsync(_ =>
            {
                calls++;
                throw original;
            }, 3, TechnicalPermissionIdempotencyModes.Executor, true, false, CancellationToken.None,
            (attempt, _) => { evidence = attempt; return Task.CompletedTask; }));
        Assert.Same(original, thrown);
        Assert.Equal(1, calls);
        Assert.NotNull(evidence);
        Assert.Equal(1, evidence.OperationAttempt);
        Assert.Equal("Failed", evidence.Status);
        Assert.NotNull(evidence.FinishedAt);
    }

    [Fact]
    public async Task CancellationKeepsTheAttemptWithABoundedIndependentEvidenceToken()
    {
        using var cancellation = new CancellationTokenSource();
        AccessImpactService.PlatformExecutionResult? evidence = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AccessImpactService.ExecuteWithRetryAsync(ct =>
            {
                cancellation.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("no alcanzado"));
            }, 3, TechnicalPermissionIdempotencyModes.Executor, true, false, cancellation.Token,
            (attempt, ct) =>
            {
                Assert.True(ct.CanBeCanceled);
                Assert.False(ct.IsCancellationRequested);
                evidence = attempt;
                return Task.CompletedTask;
            }));
        Assert.NotNull(evidence);
        Assert.Equal("Interrupted", evidence.Status);
    }

    [Fact]
    public async Task EvidencePersistenceFailureNeverTriggersAnotherExternalAttempt()
    {
        var calls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AccessImpactService.ExecuteWithRetryAsync(_ =>
            {
                calls++;
                return Task.FromResult(AccessImpactService.PlatformExecutionResult.Failed("falló"));
            }, 3, TechnicalPermissionIdempotencyModes.Executor, true, false, CancellationToken.None,
            (_, _) => throw new InvalidOperationException("evidencia no disponible")));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancellationAfterThePlatformResultDoesNotEraseItsEvidence()
    {
        using var cancellation = new CancellationTokenSource();
        AccessImpactService.PlatformExecutionResult? evidence = null;
        var result = await AccessImpactService.ExecuteWithRetryAsync(_ =>
        {
            cancellation.Cancel();
            return Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("modificación confirmada"));
        }, 0, TechnicalPermissionIdempotencyModes.None, true, false, cancellation.Token,
        (attempt, ct) =>
        {
            Assert.False(ct.IsCancellationRequested);
            Assert.True(ct.CanBeCanceled);
            evidence = attempt;
            return Task.CompletedTask;
        });
        Assert.NotNull(evidence);
        Assert.True(evidence.Verified);
        Assert.True(result.EvidenceRecorded);
    }

    [Theory]
    [InlineData("Query", true, false, false, true, "Consulta")]
    [InlineData("Query", true, false, true, false, "Consulta")]
    [InlineData("Verify", true, false, true, true, "Verificación")]
    [InlineData("RollbackVerification", true, false, false, false, "Verificación")]
    [InlineData("Grant", true, false, false, true, "Sin cambio; estado ya satisfecho")]
    [InlineData("Revoke", true, false, false, false, "Sin modificación enviada")]
    [InlineData("Grant", true, false, true, false, "Modificación enviada; efecto sujeto a verificación")]
    [InlineData("Rollback", true, false, true, true, "Modificación enviada; efecto sujeto a verificación")]
    [InlineData("Grant", true, true, false, false, "Simulación")]
    [InlineData("Grant", false, false, false, false, "Simulación")]
    public void ActivityDoesNotConfuseQueriesNoOpsAndWrites(
        string operation, bool execute, bool dryRun, bool mutationPossible, bool verified, string expected)
        => Assert.Equal(expected, AccessImpactService.DescribePlatformActivity(
            operation, execute, dryRun, mutationPossible, verified));

    [Fact]
    public void HttpPayloadCannotSupplyOrExposeTheTrustedQueueContext()
    {
        var context = new ExecutionQueueEvidenceContext(123, Guid.NewGuid(), 3, "correlación interna");
        var request = new AccessImpactRequest(ExecutionQueueContext: context);
        Assert.DoesNotContain("ExecutionQueueContext", JsonSerializer.Serialize(request));
        var forged = JsonSerializer.Deserialize<AccessImpactRequest>(
            """{"ExecutionQueueContext":{"InternalQueueItemId":123,"Attempt":99}}""");
        Assert.NotNull(forged);
        Assert.Null(forged.ExecutionQueueContext);
    }
}
