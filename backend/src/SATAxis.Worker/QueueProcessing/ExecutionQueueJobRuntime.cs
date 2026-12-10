using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

/// <summary>
/// Mantiene viva la reserva de un trabajo largo y publica progreso desde scopes
/// separados del DbContext que ejecuta la operación de negocio. El heartbeat no
/// depende de que el handler alcance un checkpoint funcional y tolera fallos
/// transitorios breves sin entregar el trabajo a otro Worker.
/// </summary>
public sealed class ExecutionQueueJobRuntime : IExecutionQueueJobRuntime, IAsyncDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ExecutionQueueJobRuntime> _logger;
    private readonly long _executionQueueItemId;
    private readonly string _workerName;
    private readonly TimeSpan _lockDuration;
    private readonly int _configuredThreads;
    private readonly long _configVersion;
    private readonly CancellationTokenSource _lifetime;
    private readonly TimeSpan _heartbeatInterval;
    private readonly TimeSpan _heartbeatTimeout;
    private readonly TimeSpan _failureTolerance;
    private Task? _heartbeatLoop;
    private Exception? _leaseFailure;
    private DateTimeOffset _lastSuccessfulLeaseRenewal;
    private int _consecutiveHeartbeatFailures;

    public ExecutionQueueJobRuntime(
        IServiceScopeFactory scopeFactory,
        ILogger<ExecutionQueueJobRuntime> logger,
        long executionQueueItemId,
        string workerName,
        TimeSpan lockDuration,
        int configuredThreads,
        long configVersion,
        CancellationToken stoppingToken,
        TimeSpan? heartbeatInterval = null
    )
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _executionQueueItemId = executionQueueItemId;
        _workerName = workerName;
        _lockDuration = lockDuration <= TimeSpan.Zero ? TimeSpan.FromMinutes(10) : lockDuration;
        _configuredThreads = configuredThreads;
        _configVersion = configVersion;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        _heartbeatInterval = heartbeatInterval ?? TimeSpan.FromSeconds(Math.Clamp((int)(_lockDuration.TotalSeconds / 3), 10, 30));
        _heartbeatTimeout = TimeSpan.FromSeconds(Math.Clamp((int)(_heartbeatInterval.TotalSeconds * 0.8), 5, 20));
        _failureTolerance = TimeSpan.FromSeconds(Math.Clamp((int)(_lockDuration.TotalSeconds * 0.45), 45, 180));
        _lastSuccessfulLeaseRenewal = DateTimeOffset.UtcNow;
    }

    public CancellationToken Token => _lifetime.Token;
    public Exception? LeaseFailure => _leaseFailure;

    public async Task StartAsync(
        CancellationToken cancellationToken
    )
    {
        await RenewLeaseWithTimeoutAsync(cancellationToken);
        _heartbeatLoop = RunHeartbeatLoopAsync();
    }

    public async Task UpdateProgressAsync(
        int? percent,
        long? current,
        long? total,
        string message,
        CancellationToken cancellationToken,
        string? checkpointToken = null
    )
    {
        ThrowIfLeaseFailed();
        using var scope = _scopeFactory.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
        var updated = await queue.UpdateOwnedProgressByInternalIdAsync(
            _executionQueueItemId,
            _workerName,
            _lockDuration,
            new UpdateExecutionQueueProgressRequest(percent, current, total, message, checkpointToken),
            cancellationToken);
        if (updated is null)
        {
            throw new ExecutionQueueLeaseLostException(_executionQueueItemId, _workerName);
        }

        _lastSuccessfulLeaseRenewal = DateTimeOffset.UtcNow;
        _consecutiveHeartbeatFailures = 0;
    }

    public async Task EnsureCanContinueAsync(
        CancellationToken cancellationToken
    )
    {
        ThrowIfLeaseFailed();
        using var scope = _scopeFactory.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
        var current = await queue.GetByInternalIdAsync(_executionQueueItemId, cancellationToken);
        if (current is null
            || current.Status != SATAxis.Domain.Entities.ExecutionQueueStatuses.Running
            || !string.Equals(current.LockedByWorkerName, _workerName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ExecutionQueueLeaseLostException(_executionQueueItemId, _workerName);
        }
        if (current.CancelRequested)
        {
            throw new ExecutionQueueControlRequestedException(current.CancelReason, cancelled: true);
        }
        if (current.PauseRequested)
        {
            throw new ExecutionQueueControlRequestedException(current.PauseReason, cancelled: false);
        }
    }

    private async Task RunHeartbeatLoopAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(_heartbeatInterval);
            while (await timer.WaitForNextTickAsync(_lifetime.Token))
            {
                try
                {
                    await RenewLeaseWithTimeoutAsync(_lifetime.Token);
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _consecutiveHeartbeatFailures++;
                    var unhealthyFor = DateTimeOffset.UtcNow - _lastSuccessfulLeaseRenewal;
                    _logger.LogWarning(
                        ex,
                        "No se pudo renovar el heartbeat del trabajo {ExecutionQueueItemId} en {WorkerName}. Fallos consecutivos={Failures}; sin renovación={ElapsedSeconds}s.",
                        _executionQueueItemId,
                        _workerName,
                        _consecutiveHeartbeatFailures,
                        Math.Round(unhealthyFor.TotalSeconds));

                    if (unhealthyFor < _failureTolerance)
                    {
                        continue;
                    }

                    _leaseFailure = ex;
                    _logger.LogError(
                        ex,
                        "La reserva del trabajo {ExecutionQueueItemId} no pudo renovarse dentro de la ventana segura; se cancela la ejecución local para evitar doble procesamiento.",
                        _executionQueueItemId);
                    _lifetime.Cancel();
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Finalización normal del trabajo o detención del servicio.
        }
    }

    private async Task RenewLeaseWithTimeoutAsync(
        CancellationToken cancellationToken
    )
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_heartbeatTimeout);

        using var scope = _scopeFactory.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
        await queue.HeartbeatByInternalIdAsync(_executionQueueItemId, _workerName, _lockDuration, timeout.Token);
        _lastSuccessfulLeaseRenewal = DateTimeOffset.UtcNow;
        _consecutiveHeartbeatFailures = 0;

        try
        {
            await queue.RegisterWorkerHeartbeatAsync(
                _workerName,
                _configuredThreads,
                1,
                "Running",
                _configVersion,
                timeout.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // El latido del trabajo ya renovó la reserva. El estado del nodo es
            // informativo y no puede cancelar una operación de negocio.
            _logger.LogWarning(ex,
                "No se pudo publicar el estado del Worker {WorkerName} para el trabajo {ExecutionQueueItemId}.",
                _workerName, _executionQueueItemId);
        }
    }

    private void ThrowIfLeaseFailed()
    {
        if (_leaseFailure is not null)
        {
            throw new InvalidOperationException(
                $"Se perdió la reserva del trabajo #{_executionQueueItemId}; la ejecución local fue cancelada para evitar doble procesamiento.",
                _leaseFailure);
        }
        _lifetime.Token.ThrowIfCancellationRequested();
    }

    public async ValueTask DisposeAsync()
    {
        if (!_lifetime.IsCancellationRequested)
        {
            _lifetime.Cancel();
        }
        if (_heartbeatLoop is not null)
        {
            try { await _heartbeatLoop; }
            catch (OperationCanceledException) { }
        }
        _lifetime.Dispose();
    }
}
