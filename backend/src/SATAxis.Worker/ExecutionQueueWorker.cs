using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Scheduling;
using SATAxis.Domain.Entities;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Worker;

public sealed class ExecutionQueueWorker : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<ExecutionQueueWorker> _logger;
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private readonly SemaphoreSlim _interactivePoller = new(1, 1);
    private int _manualStopRequested;

    public ExecutionQueueWorker(
        IServiceProvider services,
        ILogger<ExecutionQueueWorker> logger
    )
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        try { await RunAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch
        {
            _services.GetService<WorkerFailureState>()?.MarkFailure();
            throw;
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        WorkerStartupDiagnostics.EnableEventLog();
        WorkerStartupDiagnostics.Record("Servicio iniciado; comprobando SQL");
        await WaitForRuntimeReadinessAsync(stoppingToken);

        var workers = new Dictionary<int, Task>();
        var lastCapacity = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Volatile.Read(ref _manualStopRequested) != 0)
                    await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
                var pollSeconds = 20;
                try
                {
                    using var scope = _services.CreateScope();
                    var queue = scope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
                    var settings = await queue.GetSettingsAsync(stoppingToken);
                    pollSeconds = Math.Clamp(settings.PollIntervalSeconds, 1, 300);

                    foreach (var worker in workers.Where(x => x.Value.IsCompleted).ToArray())
                    {
                        workers.Remove(worker.Key);
                        if (worker.Value.IsFaulted)
                            _logger.LogError(worker.Value.Exception, "El ejecutor {WorkerIndex} terminó inesperadamente.", worker.Key);
                    }

                    var capacity = Math.Clamp(settings.Threads, 1, 32);
                    for (var index = 1; index <= capacity; index++)
                    {
                        // Un índice que sigue ejecutando conserva su tarea incluso
                        // si la capacidad bajó y volvió a subir antes de terminar.
                        if (!workers.ContainsKey(index))
                            workers.Add(index, RunWorkerLoopAsync(index, stoppingToken));
                    }
                    if (lastCapacity != capacity)
                    {
                        _logger.LogInformation(
                            "SATAxisWorker ajusta su capacidad global de {PreviousThreads} a {RuntimeThreads}; los trabajos en curso conservan su ejecución. Pausado={Paused}.",
                            lastCapacity, capacity, settings.Paused);
                        lastCapacity = capacity;
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "No se pudo actualizar la capacidad de ejecutores del Worker; se conserva la ejecución en curso y se reintentará la lectura.");
                }
                await Task.Delay(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
            }
        }
        finally
        {
            await Task.WhenAll(workers.Values);
        }
    }

    private async Task WaitForRuntimeReadinessAsync(
        CancellationToken stoppingToken
    )
    {
        using var classificationScope = _services.CreateScope();
        var classifier = classificationScope.ServiceProvider.GetRequiredService<IExecutionFailureClassifier>();
        await WorkerStartupReadiness.WaitAsync(async ct =>
        {
            using var startupScope = _services.CreateScope();
            var readiness = startupScope.ServiceProvider.GetRequiredService<IRuntimeDatabaseReadinessService>();
            await readiness.ValidateWorkerStartupAsync(ct);
        }, classifier, _logger, stoppingToken);
    }

    private async Task RunWorkerLoopAsync(
        int index,
        CancellationToken stoppingToken
    )
    {
        var workerName = $"{Environment.MachineName}-SATAxisWorker-{_instanceId}-{index}";
        var idleHeartbeat = new WorkerIdleHeartbeatPolicy();

        while (!stoppingToken.IsCancellationRequested && Volatile.Read(ref _manualStopRequested) == 0)
        {
            var pollSeconds = 20;
            ExecutionQueueItemDto? claimedItem = null;
            ExecutionQueueJobRuntime? runtimeState = null;
            try
            {
                using var scope = _services.CreateScope();
                var queue = scope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IExecutionQueueJobDispatcher>();
                var scheduler = scope.ServiceProvider.GetRequiredService<IScheduledExecutionCoordinator>();
                var settings = await queue.GetSettingsAsync(stoppingToken);
                pollSeconds = Math.Clamp(settings.PollIntervalSeconds, 1, 300);
                if (index == 1)
                {
                    await queue.RecoverStaleRunningItemsAsync(stoppingToken);
                    await scheduler.EnqueueDueAsync(DateTimeOffset.UtcNow, stoppingToken);
                    if (await TryProcessSupervisorCommandAsync(queue, workerName, settings, stoppingToken))
                    {
                        idleHeartbeat.Reset();
                        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                        continue;
                    }
                }

                if (index > settings.Threads)
                {
                    // Sólo se alcanza entre trabajos: no cancelar el runtime ni
                    // la reserva de un trabajo por una reducción de capacidad.
                    await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, "Standby", settings.ConfigVersion, stoppingToken);
                    return;
                }
                if (settings.Paused)
                {
                    var status = "Paused";
                    var now = DateTimeOffset.UtcNow;
                    if (idleHeartbeat.ShouldPublish(status, settings.Threads, settings.ConfigVersion, now))
                    {
                        await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, status, settings.ConfigVersion, stoppingToken);
                        idleHeartbeat.MarkPublished(status, settings.Threads, settings.ConfigVersion, now);
                    }
                    await Task.Delay(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
                    continue;
                }

                var idleNow = DateTimeOffset.UtcNow;
                if (idleHeartbeat.ShouldPublish("Idle", settings.Threads, settings.ConfigVersion, idleNow))
                {
                    await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, "Idle", settings.ConfigVersion, stoppingToken);
                    idleHeartbeat.MarkPublished("Idle", settings.Threads, settings.ConfigVersion, idleNow);
                }
                if (Volatile.Read(ref _manualStopRequested) != 0) return;
                var item = await queue.ClaimNextAsync(workerName, TimeSpan.FromMinutes(settings.LockMinutes), stoppingToken);
                if (item is null)
                {
                    await WaitForPendingJobAsync(settings, pollSeconds, stoppingToken);
                    continue;
                }
                claimedItem = item;

                var lockDuration = TimeSpan.FromMinutes(settings.LockMinutes);
                var runtimeLogger = scope.ServiceProvider.GetRequiredService<ILogger<ExecutionQueueJobRuntime>>();
                var scopeFactory = scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>();
                CompleteExecutionQueueItemRequest result;
                await using (var runtime = new ExecutionQueueJobRuntime(
                    scopeFactory,
                    runtimeLogger,
                    item.Id,
                    workerName,
                    lockDuration,
                    settings.Threads,
                    settings.ConfigVersion,
                    stoppingToken))
                {
                    runtimeState = runtime;
                    await runtime.StartAsync(stoppingToken);
                    var resumeMessage = item.Attempts > 1 && item.ProgressCurrent > 0
                        ? $"Reanudando ejecución batch desde checkpoint {item.ProgressCurrent}/{item.ProgressTotal}"
                        : "Inicializando ejecución batch";
                    await runtime.UpdateProgressAsync(Math.Clamp(item.ProgressPercent, 0, 100), item.ProgressCurrent, item.ProgressTotal, resumeMessage, runtime.Token);
                    result = await dispatcher.ProcessAsync(item, runtime, runtime.Token);
                    using var completionScope = _services.CreateScope();
                    var completionQueue = completionScope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
                    await completionQueue.CompleteOwnedByInternalIdAsync(item.Id, workerName,
                        result with { ExpectedAttempt = item.Attempts }, stoppingToken);
                }
                await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, "Idle", settings.ConfigVersion, stoppingToken);
                idleHeartbeat.MarkPublished("Idle", settings.Threads, settings.ConfigVersion, DateTimeOffset.UtcNow);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error no controlado en worker {WorkerName}.", workerName);
                if (claimedItem is not null && runtimeState?.LeaseFailure is not null)
                {
                    try
                    {
                        using var recoveryScope = _services.CreateScope();
                        var recoveryQueue = recoveryScope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
                        var recoveredItem = await recoveryQueue.CompleteOwnedByInternalIdAsync(
                            claimedItem.Id,
                            workerName,
                            new CompleteExecutionQueueItemRequest(
                                false,
                                "{}",
                                "No se pudo renovar la reserva del trabajo dentro de la ventana segura.",
                                Retryable: true,
                                ErrorCode: "EXECUTION_QUEUE_LEASE_RENEWAL_FAILED",
                                UserAction: "El Worker reintentará desde el último checkpoint confirmado.",
                                TechnicalDetails: $"{runtimeState.LeaseFailure.GetType().Name}: {runtimeState.LeaseFailure.Message}"),
                            stoppingToken);
                        if (recoveredItem is not null)
                        {
                            _logger.LogWarning(
                                "El trabajo {ExecutionQueueItemId} liberó su reserva y quedó preparado para reintentar desde el checkpoint {ProgressCurrent}/{ProgressTotal}.",
                                recoveredItem.Id,
                                recoveredItem.ProgressCurrent,
                                recoveredItem.ProgressTotal);
                        }
                    }
                    catch (Exception recoveryError)
                    {
                        _logger.LogWarning(
                            recoveryError,
                            "No se pudo cerrar inmediatamente la reserva fallida del trabajo {ExecutionQueueItemId}; la recuperación de cola resolverá el estado.",
                            claimedItem.Id);
                    }
                }
                try
                {
                    using var errorScope = _services.CreateScope();
                    var queue = errorScope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
                    var settings = await queue.GetSettingsAsync(stoppingToken);
                    await queue.RegisterWorkerHeartbeatAsync(
                        workerName,
                        settings.Threads,
                        0,
                        "Error",
                        settings.ConfigVersion,
                        stoppingToken);
                    idleHeartbeat.MarkPublished("Error", settings.Threads, settings.ConfigVersion, DateTimeOffset.UtcNow);
                }
                catch (Exception heartbeatError)
                {
                    idleHeartbeat.Reset();
                    _logger.LogWarning(heartbeatError, "No se pudo publicar el estado de error del worker {WorkerName}.", workerName);
                }
                await Task.Delay(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
            }
        }
    }



    private async Task WaitForPendingJobAsync(WorkerRuntimeSettingsDto settings, int pollSeconds, CancellationToken ct)
    {
        var reports = settings.Queues.FirstOrDefault(queue => queue.QueueName == ExecutionQueueNames.ReportViews);
        if (reports is not { Enabled: true } || !await _interactivePoller.WaitAsync(0, ct))
        {
            await Task.Delay(TimeSpan.FromSeconds(pollSeconds), ct);
            return;
        }
        try
        {
            // Un solo ejecutor ocioso por instancia revisa metadatos pequeños.
            // No adelantar la recuperación, los horarios ni el polling de las otras colas.
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var interval = TimeSpan.FromSeconds(pollSeconds);
            while (elapsed.Elapsed < interval)
            {
                var remaining = interval - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero) return;
                await Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1), ct);
                using var scope = _services.CreateScope();
                var views = scope.ServiceProvider.GetService<IReportViewService>();
                if (views is null || await views.HasPendingViewAsync(reports.MaxConcurrency, ct)) return;
            }
        }
        finally { _interactivePoller.Release(); }
    }

    internal async Task<bool> TryProcessSupervisorCommandAsync(
        IExecutionQueueService queue,
        string workerName,
        WorkerRuntimeSettingsDto settings,
        CancellationToken stoppingToken
    )
    {
        var command = await queue.ClaimControlCommandAsync(workerName, stoppingToken);
        if (command is null)
        {
            return false;
        }

        if (string.Equals(command.CommandType, WorkerControlCommandTypes.ReloadConfiguration, StringComparison.OrdinalIgnoreCase))
        {
            await queue.CompleteControlCommandByInternalIdAsync(command.InternalId, new CompleteWorkerControlCommandRequest(true, "Recarga lógica aceptada por el Worker."), stoppingToken);
            await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, "Reloaded", settings.ConfigVersion + 1, stoppingToken);
            return true;
        }

        if (string.Equals(command.CommandType, WorkerControlCommandTypes.RestartService, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var restart = _services.GetRequiredService<IManualWorkerRestart>();
                using var prepared = await restart.PrepareAsync(stoppingToken);
                await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, "Restarting", settings.ConfigVersion, stoppingToken);
                await queue.CompleteControlCommandByInternalIdAsync(command.InternalId,
                    new CompleteWorkerControlCommandRequest(true, "Reinicio manual preparado. La orden puntual iniciará el servicio después de finalizar esta instancia."), stoppingToken);
                await prepared.CommitAsync(stoppingToken);
                _logger.LogWarning("Reinicio manual del Worker solicitado desde SATAxis. CommandId={CommandId}", command.InternalId);
                RequestManualStop();
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError("No se pudo preparar el reinicio manual del Worker. Tipo={ErrorType}", error.GetType().Name);
                await queue.CompleteControlCommandByInternalIdAsync(command.InternalId,
                    new CompleteWorkerControlCommandRequest(false, string.Empty,
                        "No se pudo preparar el reinicio manual. El Worker continúa activo; revise sus permisos y el diagnóstico de Windows."), stoppingToken);
            }
            return true;
        }

        if (string.Equals(command.CommandType, WorkerControlCommandTypes.StopService, StringComparison.OrdinalIgnoreCase))
        {
            await queue.RegisterWorkerHeartbeatAsync(workerName, settings.Threads, 0, "Stopping", settings.ConfigVersion, stoppingToken);
            await queue.CompleteControlCommandByInternalIdAsync(command.InternalId, new CompleteWorkerControlCommandRequest(true, "Detención física segura iniciada."), stoppingToken);
            RequestManualStop();
            return true;
        }

        await queue.CompleteControlCommandByInternalIdAsync(command.InternalId, new CompleteWorkerControlCommandRequest(false, string.Empty, $"Comando no soportado: {command.CommandType}"), stoppingToken);
        return true;
    }

    private void RequestManualStop()
    {
        var lifetime = _services.GetRequiredService<IHostApplicationLifetime>();
        Interlocked.Exchange(ref _manualStopRequested, 1);
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            lifetime.StopApplication();
        }, CancellationToken.None);
    }
}
