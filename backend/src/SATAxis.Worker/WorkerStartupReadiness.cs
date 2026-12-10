using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker;

/// <summary>Espera de infraestructura sin consumir intentos de trabajos.</summary>
internal static class WorkerStartupReadiness
{
    internal static async Task WaitAsync(
        Func<CancellationToken, Task> probe,
        IExecutionFailureClassifier classifier,
        ILogger logger,
        CancellationToken stoppingToken,
        TimeSpan? attemptTimeout = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var timeout = attemptTimeout ?? TimeSpan.FromSeconds(15);
        delayAsync ??= static (delay, ct) => Task.Delay(delay, ct);
        var attempt = 0;
        while (true)
        {
            stoppingToken.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            deadline.CancelAfter(timeout);
            try
            {
                // El proveedor recibe el token; no abandonar un probe vivo con WaitAsync.
                await probe(deadline.Token);
                stoppingToken.ThrowIfCancellationRequested();
                logger.LogInformation("Contrato runtime de SQL Server aprobado; el Worker puede consumir la cola.");
                WorkerStartupDiagnostics.Record("Base disponible para el procesamiento");
                return;
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(stoppingToken);
            }
            catch (Exception error)
            {
                var failure = deadline.IsCancellationRequested
                    ? classifier.Classify(new SataxisExecutionException("SQL_READINESS_TIMEOUT",
                        "La comprobación de SQL agotó su plazo por intento.", retryable: true, innerException: error))
                    : classifier.Classify(error);
                if (!failure.Retryable)
                {
                    logger.LogCritical("El Worker no puede consumir la cola. Código={ErrorCode}; Acción={UserAction}",
                        failure.ErrorCode, failure.UserAction);
                    throw new InvalidOperationException(
                        $"Worker detenido por contrato runtime no recuperable ({failure.ErrorCode}). {failure.Summary} {failure.UserAction}", error);
                }

                attempt = Math.Min(attempt + 1, 12);
                var delay = TimeSpan.FromSeconds(attempt * 5);
                logger.LogWarning("El Worker espera disponibilidad de SQL. Código={ErrorCode}; próxima comprobación en {DelaySeconds}s.",
                    failure.ErrorCode, (int)delay.TotalSeconds);
                await delayAsync(delay, stoppingToken);
            }
        }
    }
}
