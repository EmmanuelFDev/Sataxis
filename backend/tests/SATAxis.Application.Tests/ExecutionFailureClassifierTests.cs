using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionFailureClassifierTests
{
    [Theory]
    [InlineData(-1, "REGISTRATION_RESERVATION_TIMEOUT")]
    [InlineData(-2, "REGISTRATION_RESERVATION_CANCELLED")]
    [InlineData(-3, "REGISTRATION_RESERVATION_DEADLOCK")]
    [InlineData(-999, "REGISTRATION_RESERVATION_FAILED")]
    public async Task RegistrationFailurePreservesItsCauseAndRequiresManualReview(int sqlReturnCode, string expectedCode)
    {
        var reservation = new RegistrationReservationException(sqlReturnCode, "Recurso de prueba password=secreto-simulado", 3, 4800);
        foreach (var exception in new Exception[] { reservation,
            new InvalidOperationException("Fallo exterior", reservation),
            new AggregateException("Lote fallido", new InvalidOperationException("Otro error"), reservation) })
        {
            var failure = new ExecutionFailureClassifier().Classify(exception);
            Assert.Equal(expectedCode, failure.ErrorCode);
            Assert.Equal(reservation.Message, failure.Summary);
            Assert.False(failure.Retryable);
            Assert.Contains("manualmente", failure.UserAction);
            Assert.Contains($"resultado SQL {sqlReturnCode}", failure.TechnicalDetails);
            Assert.Contains("intentos: 3; espera: 4800 ms", failure.TechnicalDetails);
            Assert.Contains("[REDACTED]", failure.TechnicalDetails);
            Assert.DoesNotContain("secreto-simulado", failure.TechnicalDetails);

            var dispatcher = new ExecutionQueueJobDispatcher(
                [new ThrowingQueueHandler("Fallo controlado", exception)], new ExecutionFailureClassifier(),
                NullLogger<ExecutionQueueJobDispatcher>.Instance);
            var completion = await dispatcher.ProcessAsync(CreateQueueItem("{}"), new PassiveQueueRuntime(), CancellationToken.None);
            Assert.False(completion.Success);
            Assert.False(completion.Retryable);
            Assert.Equal(expectedCode, completion.ErrorCode);
            Assert.DoesNotContain("secreto-simulado", completion.TechnicalDetails);
        }
    }

    [Fact]
    public void RegistrationFailureDoesNotOverrideTheKnownExternalMutationPolicy()
    {
        var exception = new SataxisExecutionException("ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM",
            "Cambio externo posiblemente aplicado", retryable: false,
            innerException: new RegistrationReservationException(-1, "Recurso de prueba", 1, 1500));
        var failure = new ExecutionFailureClassifier().Classify(exception);
        Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM", failure.ErrorCode);
        Assert.False(failure.Retryable);
    }

    [Fact]
    public void CapturedConcurrencyEvidenceIsRedactedAlsoInTheStructuredResult()
    {
        const string secret = "clave-simulada-de-prueba";
        var exception = new DbUpdateConcurrencyException("Conflicto de prueba");
        PersistenceConcurrencyDiagnostic.Attach(exception, new([
            new(nameof(TechnicalPlatform), "sataxis.TechnicalPlatform", "Modified",
                new Dictionary<string, string> { ["Id"] = "1", ["password"] = secret },
                new Dictionary<string, string> { ["RowVersion"] = "0x01" },
                new Dictionary<string, string> { ["RowVersion"] = "0x01" },
                new Dictionary<string, string> { ["RowVersion"] = "0x02" }, "Fila presente")
        ], "Preparación de prueba", false));
        var failure = new ExecutionFailureClassifier().Classify(exception);
        Assert.DoesNotContain(secret, failure.TechnicalDetails);
        Assert.DoesNotContain(secret, failure.ResultJson);
        using var result = JsonDocument.Parse(failure.ResultJson);
        Assert.Equal("[REDACTED]", result.RootElement.GetProperty("persistence").GetProperty("entries")[0]
            .GetProperty("primaryKey").GetProperty("password").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DispatcherPreservesTheMutationPhaseUsedByTheQueueAndMonitor(bool mutationStarted)
    {
        var exception = AccessImpactService.CreateAccessRemediationExecutionException(
            new TimeoutException("Tiempo de espera agotado."), mutationStarted);
        var dispatcher = new ExecutionQueueJobDispatcher(
            [new ThrowingQueueHandler("Falla controlada", exception)], new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(CreateQueueItem("{}"), new PassiveQueueRuntime(), CancellationToken.None);
        Assert.False(completion.Success);
        Assert.Equal(!mutationStarted, completion.Retryable);
        Assert.Equal(!mutationStarted, AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(completion.ResultJson));
    }

    [Fact]
    public async Task DispatcherIncludesTheFailureCauseWhenTheHandlerHasNoResult()
    {
        var dispatcher = new ExecutionQueueJobDispatcher(
            [new ThrowingQueueHandler("Falla controlada", new InvalidOperationException("El destino requiere revisión."))],
            new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(CreateQueueItem("{}"), new PassiveQueueRuntime(), CancellationToken.None);
        Assert.False(completion.Success);
        Assert.False(completion.Retryable);
        using var result = JsonDocument.Parse(completion.ResultJson);
        Assert.Equal(completion.ErrorMessage, result.RootElement.GetProperty("message").GetString());
        Assert.Equal(completion.ErrorCode, result.RootElement.GetProperty("errorCode").GetString());
        // El fallback conserva el diagnóstico sin inventar una fase externa segura.
        Assert.False(result.RootElement.TryGetProperty("externalMutationStarted", out _));
    }

    [Fact]
    public async Task DispatcherPreservesIdentityFailureCauseAndManualRetryPolicy()
    {
        var failure = new SataxisExecutionException(AccessRemediationFailureCodes.IdentityNotFound,
            "Cuenta externa no encontrada.", retryable: false, userAction: "Corrija y reintente manualmente.",
            resultJson: "{\"externalMutationStarted\":false}");
        var dispatcher = new ExecutionQueueJobDispatcher(
            [new ThrowingQueueHandler("Falla controlada", failure)], new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(CreateQueueItem("{}"), new PassiveQueueRuntime(), CancellationToken.None);
        Assert.False(completion.Success);
        Assert.False(completion.Retryable);
        Assert.Equal(AccessRemediationFailureCodes.IdentityNotFound, completion.ErrorCode);
        Assert.Contains("Cuenta externa no encontrada", completion.ErrorMessage);
        Assert.Empty(completion.WaitingReasonCode);
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(completion.ResultJson));
    }

    [Fact]
    public void ClassifyRecognizesDirectOptimisticConcurrencyFailure()
    {
        var failure = new ExecutionFailureClassifier().Classify(
            new DbUpdateConcurrencyException("Conflicto de concurrencia simulado."));

        Assert.Equal("DATABASE_CONCURRENCY_CONFLICT", failure.ErrorCode);
        Assert.False(failure.Retryable);
        Assert.Contains("persistencia interna", failure.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("conectividad", failure.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ClassifyRecognizesWrappedOptimisticConcurrencyFailure()
    {
        var failure = new ExecutionFailureClassifier().Classify(
            new InvalidOperationException(
                "Fallo exterior.",
                new DbUpdateConcurrencyException("Conflicto interior.")));

        Assert.Equal("DATABASE_CONCURRENCY_CONFLICT", failure.ErrorCode);
        Assert.False(failure.Retryable);
    }

    [Fact]
    public void ClassifyPreservesPhaseSpecificConcurrencyPolicyWhenWrapped()
    {
        var failure = new ExecutionFailureClassifier().Classify(
            new InvalidOperationException(
                "Fallo exterior.",
                new SataxisExecutionException(
                    "ACCESS_REMEDIATION_CONCURRENCY_BEFORE_PLATFORM",
                    "La persistencia cambió antes de ejecutar la plataforma.",
                    retryable: true,
                    userAction: "Reintentar desde la cola.")));

        Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_BEFORE_PLATFORM", failure.ErrorCode);
        Assert.True(failure.Retryable);
        Assert.Equal("Reintentar desde la cola.", failure.UserAction);

        var afterPlatform = new ExecutionFailureClassifier().Classify(
            new InvalidOperationException(
                "Fallo exterior.",
                AccessImpactService.CreateAccessRemediationConcurrencyException(
                    Guid.NewGuid(),
                    AccessRemediationStatuses.Running,
                    platformEffectPossible: true,
                    new DbUpdateConcurrencyException("Conflicto interior."))));

        Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM", afterPlatform.ErrorCode);
        Assert.False(afterPlatform.Retryable);
    }

    [Fact]
    public void ClassifyPreservesSafeStructuredTechnicalDetailsAndRedactsSecrets()
    {
        const string secret = "clave-no-persistir";
        var exception = new SataxisExecutionException(
            "DATABASE_CONCURRENCY_CONFLICT",
            "Conflicto persistente en la planificación interna.",
            retryable: false,
            technicalDetails: $"{{\"entityType\":\"Person\",\"primaryKey\":{{\"Id\":\"103\"}},\"password\":\"{secret}\"}}");

        var failure = new ExecutionFailureClassifier().Classify(exception);

        Assert.Contains("\"entityType\":\"Person\"", failure.TechnicalDetails, StringComparison.Ordinal);
        Assert.Contains("\"Id\":\"103\"", failure.TechnicalDetails, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", failure.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, failure.TechnicalDetails, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("password=Novasys-Secret token=opaque-token", "Novasys-Secret", "opaque-token")]
    [InlineData("Password=SqlSecret;Server=sql01", "SqlSecret", "")]
    [InlineData("Bearer abc.def-123_456", "abc.def-123_456", "")]
    [InlineData("{\"clientSecret\":\"json-secret\"}", "json-secret", "")]
    public void ClassifyRedactsSecretsFromPersistedFailureFields(
        string message,
        string firstSecret,
        string secondSecret
    )
    {
        var failure = new ExecutionFailureClassifier().Classify(new InvalidOperationException(message));

        Assert.Equal("UNEXPECTED_EXECUTION_ERROR", failure.ErrorCode);
        Assert.Contains("[REDACTED]", failure.Summary, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", failure.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(firstSecret, failure.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(firstSecret, failure.TechnicalDetails, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(secondSecret))
        {
            Assert.DoesNotContain(secondSecret, failure.Summary, StringComparison.Ordinal);
            Assert.DoesNotContain(secondSecret, failure.TechnicalDetails, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DispatcherReturnsFailedWorkWithoutPersistingInternalSecrets()
    {
        const string password = "worker-secret";
        const string token = "worker-token";
        var dispatcher = new ExecutionQueueJobDispatcher(
            new IExecutionQueueJobHandler[] { new ThrowingQueueHandler($"password={password} token={token}") },
            new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var item = CreateQueueItem(string.Empty);

        var completed = await dispatcher.ProcessAsync(item, new PassiveQueueRuntime(), CancellationToken.None);

        Assert.False(completed.Success);
        Assert.False(completed.Retryable);
        Assert.Equal("UNEXPECTED_EXECUTION_ERROR", completed.ErrorCode);
        Assert.Contains("[REDACTED]", completed.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", completed.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(password, completed.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(token, completed.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(password, completed.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(token, completed.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(password, completed.ResultJson, StringComparison.Ordinal);
        Assert.DoesNotContain(token, completed.ResultJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DispatcherPreservesExistingGovernanceMetadataWhenWorkCompletes()
    {
        var existingResultJson = JsonSerializer.Serialize(new
        {
            approvalCount = 1,
            requiredApprovalCount = 1,
            workerDispatch = new
            {
                group = "AccessModelChange",
                mode = "AutomaticAfterApproval",
                status = "Queued"
            },
            success = false,
            diagnostic = "resultado anterior"
        });
        var dispatcher = new ExecutionQueueJobDispatcher(
            new IExecutionQueueJobHandler[] { new ReturningQueueHandler() },
            new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);

        var completed = await dispatcher.ProcessAsync(
            CreateQueueItem(existingResultJson),
            new PassiveQueueRuntime(),
            CancellationToken.None);

        Assert.True(completed.Success);
        using var result = JsonDocument.Parse(completed.ResultJson);
        Assert.Equal(1, result.RootElement.GetProperty("approvalCount").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        Assert.Equal(
            "AutomaticAfterApproval",
            result.RootElement.GetProperty("workerDispatch").GetProperty("mode").GetString());
        Assert.True(result.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(2, result.RootElement.GetProperty("processed").GetInt32());
        Assert.False(result.RootElement.TryGetProperty("diagnostic", out _));
    }

    [Theory]
    [InlineData("CertificationCampaign.Execute")]
    [InlineData("CertificationCampaign.RetryFailedSources")]
    [InlineData("certificationcampaign.execute")]
    [InlineData("OtroTrabajo")]
    public async Task DispatcherDoesNotLoseCompletedResultToAnotherProgressOrControlCallback(string jobType)
    {
        var runtime = new PassiveQueueRuntime();
        var dispatcher = new ExecutionQueueJobDispatcher([new ReturningQueueHandler(onCompleted: () => runtime.Completed = true)],
            new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var result = await dispatcher.ProcessAsync(CreateQueueItem("{}") with { JobType = jobType }, runtime, CancellationToken.None);
        Assert.True(result.Success);
        Assert.True(runtime.Completed);
        Assert.Empty(runtime.Progress);
    }

    private static ExecutionQueueItemDto CreateQueueItem(string resultJson)
    {
        return new(
            Id: 1,
            PublicId: Guid.NewGuid(),
            QueueName: "certification",
            JobType: "CertificationCampaign.InternalFailureTest",
            OperationType: string.Empty,
            OperationVersion: 1,
            Status: "Running",
            Priority: "Normal",
            PriorityWeight: 100,
            PayloadJson: "{}",
            RequestSource: "Test",
            EntityType: "CertificationCampaign",
            EntityId: null,
            EntitySequence: null,
            PredecessorExecutionQueueItemId: null,
            ParentExecutionQueueItemId: null,
            CorrelationId: "internal-failure-test",
            AvailableAt: DateTimeOffset.UtcNow,
            StartedAt: DateTimeOffset.UtcNow,
            FinishedAt: null,
            LockedUntil: null,
            LockedByWorkerName: "test-worker",
            Attempts: 1,
            MaxAttempts: 1,
            LastHeartbeatAt: null,
            ProgressPercent: 0,
            ProgressCurrent: 0,
            ProgressTotal: 1,
            ProgressMessage: string.Empty,
            WaitingForExecutionQueueItemId: null,
            WaitingForResource: string.Empty,
            WaitingReasonCode: string.Empty,
            LastProgressAt: null,
            PauseRequested: false,
            PausedAt: null,
            PauseReason: string.Empty,
            CancelRequested: false,
            CancelRequestedAt: null,
            CancelReason: string.Empty,
            ResultJson: resultJson,
            ErrorMessage: string.Empty);
    }

    private sealed class ThrowingQueueHandler(string message, Exception? exception = null) : IExecutionQueueJobHandler
    {
        public bool IsFallback => false;
        public bool CanHandle(string jobType)
        {
            return true;
        }
        public Task<object> HandleAsync(
            ExecutionQueueJobContext context,
            CancellationToken cancellationToken
        )
        {
            throw exception ?? new InvalidOperationException(message);
        }
    }

    private sealed class ReturningQueueHandler(object? result = null, Action? onCompleted = null) : IExecutionQueueJobHandler
    {
        public bool IsFallback => false;
        public bool CanHandle(string jobType)
        {
            return true;
        }
        public Task<object> HandleAsync(
            ExecutionQueueJobContext context,
            CancellationToken cancellationToken
        )
        {
            onCompleted?.Invoke();
            return Task.FromResult(result ?? new { success = true, processed = 2 });
        }
    }

    private sealed class PassiveQueueRuntime : IExecutionQueueJobRuntime
    {
        public bool Completed { get; set; }
        public List<int?> Progress { get; } = [];
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(
            int? percent,
            long? current,
            long? total,
            string message,
            CancellationToken cancellationToken,
            string? checkpointToken = null
        )
        {
            if (Completed) throw new InvalidOperationException("No se debe perder el resultado por un callback posterior.");
            Progress.Add(percent);
            return Task.CompletedTask;
        }
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            if (Completed) throw new InvalidOperationException("No se debe repetir el control después del resultado.");
            return Task.CompletedTask;
        }
    }
}
