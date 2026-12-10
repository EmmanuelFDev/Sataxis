using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Diagnostics;
using SATAxis.Application.Operations;

namespace SATAxis.Worker.QueueProcessing;

public sealed class ExecutionQueueJobDispatcher : IExecutionQueueJobDispatcher
{
    private readonly IReadOnlyList<IExecutionQueueJobHandler> _handlers;
    private readonly IExecutionFailureClassifier _failureClassifier;
    private readonly ILogger<ExecutionQueueJobDispatcher> _logger;
    private readonly IExternalOperationErrorDiagnostics? _externalErrors;

    public ExecutionQueueJobDispatcher(
        IEnumerable<IExecutionQueueJobHandler> handlers,
        IExecutionFailureClassifier failureClassifier,
        ILogger<ExecutionQueueJobDispatcher> logger,
        IExternalOperationErrorDiagnostics? externalErrors = null
    )
    {
        _handlers = handlers.ToList();
        _failureClassifier = failureClassifier;
        _logger = logger;
        _externalErrors = externalErrors;
    }

    public async Task<CompleteExecutionQueueItemRequest> ProcessAsync(
        ExecutionQueueItemDto item,
        IExecutionQueueJobRuntime runtime,
        CancellationToken cancellationToken
    )
    {
        using var notificationContext = new SATAxis.Application.Notifications.NotificationExecutionScope(item.PublicId);
        using var errorContext = _externalErrors?.UseContext(
            new("Worker", item.JobType, JobId: item.PublicId, CorrelationId: item.CorrelationId));
        try
        {
            var completion = ExecutionQueueCompletionCheckpoint.Read(item.ResultJson, item.PublicId,
                item.JobType, item.EntityType, item.EntityId, item.PayloadJson);
            if (completion is not null) return completion with { ExpectedAttempt = item.Attempts };
            if (ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson))
                throw new InvalidOperationException(ExecutionQueueCompletionCheckpoint.ReadDependencyWait(item.ResultJson,
                    item.PublicId, item.JobType, item.EntityType, item.EntityId, item.PayloadJson) is not null
                    ? ExecutionQueueCompletionCheckpoint.DependencyWaitMessage : ExecutionQueueCompletionCheckpoint.InvalidScopeMessage);
            await runtime.EnsureCanContinueAsync(cancellationToken);
            var payload = QueuePayload.Parse(item.PayloadJson);
            var context = new ExecutionQueueJobContext(item, payload, runtime);
            var handler = ResolveHandler(item.JobType);

            await context.EnsureCanContinueAsync(cancellationToken);
            var result = await handler.HandleAsync(context, cancellationToken);
            // CompleteOwned registra sólo resultados terminales. Una espera por dependencia
            // debe volver al handler al finalizar la operación que la bloquea.
            return new CompleteExecutionQueueItemRequest(
                true,
                MergeResultJson(item.ResultJson, JsonSerializer.Serialize(result)),
                string.Empty);
        }
        catch (ExecutionQueueControlRequestedException ex)
        {
            return PreserveExistingResult(
                item.ResultJson,
                BuildFailure(ex, retryOverride: false, codeOverride: "EXECUTION_CONTROL_REQUESTED"));
        }
        catch (ExecutionQueueLeaseLostException)
        {
            throw;
        }
        catch (OperationCanceledException) when (runtime.Token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var failure = _failureClassifier.Classify(ex);
            _logger.LogError(
                "Falló el trabajo batch {ExecutionQueueItemId} {JobType}. Tipo={ExceptionType}; Código={ErrorCode}; Retryable={Retryable}; Resumen={Summary}; Detalle={TechnicalDetails}",
                item.Id,
                item.JobType,
                ex.GetType().FullName,
                failure.ErrorCode,
                failure.Retryable,
                failure.Summary,
                failure.TechnicalDetails);
            return PreserveExistingResult(item.ResultJson, BuildFailure(failure));
        }
    }

    private static CompleteExecutionQueueItemRequest PreserveExistingResult(
        string existingResultJson,
        CompleteExecutionQueueItemRequest completion
    )
    {
        return completion with { ResultJson = MergeResultJson(existingResultJson, completion.ResultJson) };
    }

    private static string MergeResultJson(
        string existingResultJson,
        string currentResultJson
    )
    {
        if (string.IsNullOrWhiteSpace(existingResultJson))
        {
            return currentResultJson;
        }
        if (string.IsNullOrWhiteSpace(currentResultJson))
        {
            return existingResultJson;
        }

        try
        {
            if (JsonNode.Parse(existingResultJson) is not JsonObject existing
                || JsonNode.Parse(currentResultJson) is not JsonObject current)
            {
                return currentResultJson;
            }

            var merged = (JsonObject)current.DeepClone();
            foreach (var property in existing)
            {
                if (IsGovernanceMetadataProperty(property.Key) && !merged.ContainsKey(property.Key))
                {
                    merged[property.Key] = property.Value?.DeepClone();
                }
            }
            return merged.ToJsonString();
        }
        catch (JsonException)
        {
            return currentResultJson;
        }
    }

    private static bool IsGovernanceMetadataProperty(
        string propertyName
    )
    {
        return propertyName.Equals("workerDispatch", StringComparison.OrdinalIgnoreCase)
               || propertyName.Equals("requiredApprovalCount", StringComparison.OrdinalIgnoreCase)
               || propertyName.StartsWith("approval", StringComparison.OrdinalIgnoreCase)
               || propertyName.StartsWith("approved", StringComparison.OrdinalIgnoreCase);
    }

    private CompleteExecutionQueueItemRequest BuildFailure(
        Exception exception,
        bool? retryOverride = null,
        string? codeOverride = null
    )
    {
        var failure = _failureClassifier.Classify(exception);
        if (retryOverride.HasValue || !string.IsNullOrWhiteSpace(codeOverride))
        {
            failure = failure with
            {
                Retryable = retryOverride ?? failure.Retryable,
                ErrorCode = string.IsNullOrWhiteSpace(codeOverride) ? failure.ErrorCode : codeOverride
            };
        }
        return BuildFailure(failure);
    }

    private static CompleteExecutionQueueItemRequest BuildFailure(
        ExecutionFailureDescriptor failure
    )
    {
        var resultJson = string.IsNullOrWhiteSpace(failure.ResultJson)
            ? JsonSerializer.Serialize(new
            {
                errorCode = failure.ErrorCode,
                message = failure.Summary,
                retryable = failure.Retryable,
                userAction = failure.UserAction,
                diagnostic = failure.TechnicalDetails
            })
            : failure.ResultJson;

        return new CompleteExecutionQueueItemRequest(
            false,
            resultJson,
            failure.Summary,
            failure.Retryable,
            failure.ErrorCode,
            failure.UserAction,
            failure.TechnicalDetails);
    }

    private IExecutionQueueJobHandler ResolveHandler(
        string jobType
    )
    {
        return _handlers.FirstOrDefault(x => !x.IsFallback && x.CanHandle(jobType))
            ?? _handlers.First(x => x.IsFallback);
    }
}
