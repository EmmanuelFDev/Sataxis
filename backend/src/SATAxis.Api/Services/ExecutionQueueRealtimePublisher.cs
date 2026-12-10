using Microsoft.AspNetCore.SignalR;
using SATAxis.Api.Hubs;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Services;

public sealed class ExecutionQueueRealtimePublisher : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly IHubContext<ExecutionQueueHub> _hub;
    private readonly GovernedOperationsRealtimeNotifier _governedOperations;
    private readonly NotificationRealtimeNotifier? _notifications;
    private readonly ExecutionQueueRealtimeSubscribers _subscribers;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ExecutionQueueRealtimePublisher> _logger;
    private long? _lastPublishedLogId;
    private DateTimeOffset _lastMetricsPublishedAt = DateTimeOffset.MinValue;

    public ExecutionQueueRealtimePublisher(
        IServiceProvider services,
        IHubContext<ExecutionQueueHub> hub,
        GovernedOperationsRealtimeNotifier governedOperations,
        ExecutionQueueRealtimeSubscribers subscribers,
        IConfiguration configuration,
        ILogger<ExecutionQueueRealtimePublisher> logger,
        NotificationRealtimeNotifier? notifications = null
    )
    {
        _services = services;
        _hub = hub;
        _governedOperations = governedOperations;
        _notifications = notifications;
        _subscribers = subscribers;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        var enabled = _configuration.GetValue("SATAxis:ExecutionQueueRealtime:Enabled", true);
        if (!enabled)
        {
            return;
        }
        var intervalSeconds = Math.Clamp(_configuration.GetValue("SATAxis:ExecutionQueueRealtime:IntervalSeconds", 2), 2, 60);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                var queue = scope.ServiceProvider.GetRequiredService<IExecutionQueueService>();
                var states = scope.ServiceProvider.GetRequiredService<IGovernedEntityStateQueryService>();
                var audience = _subscribers.HasSubscribers
                    ? await _subscribers.ReadAudienceAsync(scope.ServiceProvider.GetRequiredService<IResourcePermissionEvaluator>(), stoppingToken)
                    : new ExecutionQueueRealtimeAudience([], [], [], []);
                var jobsChanged = await PublishChangesAsync(queue, states, audience, stoppingToken);
                var now = DateTimeOffset.UtcNow;
                if (audience.Metrics.Count > 0 &&
                    (jobsChanged || now - _lastMetricsPublishedAt >= TimeSpan.FromSeconds(30)))
                {
                    var metrics = await queue.MetricsAsync(stoppingToken);
                    foreach (var group in audience.Metrics.GroupBy(id => (audience.Settings.Contains(id), audience.Logs.Contains(id))))
                        await _hub.Clients.Clients(group.ToArray()).SendAsync("queueMetrics",
                            metrics.ForConsole(group.Key.Item1, group.Key.Item2), stoppingToken);
                    if (jobsChanged)
                    {
                        await _hub.Clients.Clients(audience.Metrics).SendAsync("queueJobs", new { running = metrics.RunningItems, pending = metrics.PendingItems }, stoppingToken);
                    }
                    _lastMetricsPublishedAt = now;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "No se pudo publicar actualización en tiempo real de la cola del Worker.");
            }

            await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
        }
    }

    private async Task<bool> PublishChangesAsync(
        IExecutionQueueService queue,
        IGovernedEntityStateQueryService states,
        ExecutionQueueRealtimeAudience audience,
        CancellationToken cancellationToken
    )
    {
        ExecutionQueueRealtimeBatchDto batch;
        var jobsChanged = false;
        do
        {
            batch = await queue.RealtimeChangesAsync(_lastPublishedLogId, cancellationToken: cancellationToken);
            _lastPublishedLogId = batch.Cursor;

            if (batch.ProgressUpdates.Count > 0 && audience.Jobs.Count > 0)
            {
                foreach (var progress in batch.ProgressUpdates)
                {
                    await _hub.Clients.Clients(audience.Jobs)
                        .SendAsync("executionQueueProgressChanged", progress, cancellationToken);
                }
            }

            if (batch.Items.Count > 0)
            {
                jobsChanged = true;
                if (audience.Jobs.Count > 0)
                {
                    await _hub.Clients.Clients(audience.Jobs)
                        .SendAsync("executionQueueJobsChanged", batch.Items, cancellationToken);
                }

                var governedItems = SelectGovernedRealtimeItems(batch.Items.Where(item => GovernedExecutionQueueJobTypes.Contains(item.JobType)
                                            || item.ParentExecutionQueueItemId.HasValue
                                            // También cambian accesos sin pertenecer a una tarea del modelo.
                                            || item.JobType is ExecutionQueueTypes.AccessRemediationExecution
                                                or ExecutionQueueTypes.AccessRemediationObservation
                                                or ExecutionQueueTypes.GrantPermission
                                                or ExecutionQueueTypes.RevokePermission
                                                or ExecutionQueueTypes.AccessModelPersonReconciliation
                                                or ExecutionQueueTypes.ConnectorRead
                                                or ExecutionQueueTypes.ReportGeneration
                                                or ExecutionQueueTypes.ScheduledJob
                                                or ExecutionQueueTypes.CertificationCampaign
                                                or CertificationCampaignQueueJobTypes.Execute
                                                or CertificationCampaignQueueJobTypes.RetryFailedSources
                                                or CertificationCampaignQueueJobTypes.RemediateRun)
                    .ToArray());
                var directlyChangedOperationIds = batch.DirectlyChangedOperationIds;
                var publicIds = await ResolveEntityPublicIdsAsync(states, governedItems, cancellationToken);
                var governedChanges = governedItems
                    .Select(item => TryToGovernedRealtimeChange(
                        item,
                        item.EntityId is { } entityId
                            && publicIds.TryGetValue((item.EntityType, entityId), out var publicId)
                            && publicId != Guid.Empty ? publicId : (Guid?)null,
                        directlyChangedOperationIds.Contains(item.PublicIdentifier),
                        out var change) ? change : null)
                    .OfType<GovernedOperationRealtimeChangeDto>()
                    .ToArray();
                if (governedChanges.Length > 0)
                {
                    await _governedOperations.PublishAsync(
                        governedChanges,
                        cancellationToken);
                }
                else if (_notifications is not null)
                {
                    // Los resultados no gobernados (por ejemplo reportes) también
                    // pueden generar avisos. Despierta el centro una sola vez por
                    // lote; el cliente reconciliará el snapshot autorizado.
                    await _notifications.PublishAsync(cancellationToken);
                }
            }

            if (batch.Logs.Count > 0 && audience.Logs.Count > 0)
            {
                await _hub.Clients.Clients(audience.Logs)
                    .SendAsync("executionQueueItemLogsChanged", batch.Logs, cancellationToken);
            }
        }
        while (batch.HasMore && !cancellationToken.IsCancellationRequested);
        return jobsChanged;
    }

    internal static bool TryToGovernedRealtimeChange(
        ExecutionQueueItemDto item,
        Guid? entityPublicId,
        out GovernedOperationRealtimeChangeDto? change)
        => TryToGovernedRealtimeChange(item, entityPublicId, true, out change);

    internal static bool TryToGovernedRealtimeChange(
        ExecutionQueueItemDto item,
        Guid? entityPublicId,
        bool directlyChanged,
        out GovernedOperationRealtimeChangeDto? change)
    {
        if (!GovernedRealtimeEntityTypes.TryNormalize(item.EntityType, out var entityType))
        {
            change = null;
            return false;
        }

        var changeKind = !directlyChanged
            ? GovernedOperationRealtimeChangeKinds.OperationalState
            : item.Status == ExecutionQueueStatuses.Completed
            ? item.OperationType is ExecutionOperationTypes.Create
                or ExecutionOperationTypes.Delete
                or ExecutionOperationTypes.AssignRelation
                or ExecutionOperationTypes.RemoveRelation
                or ExecutionOperationTypes.AddAdditionalLaborRole
                or ExecutionOperationTypes.AddContextualLaborRole
                or ExecutionOperationTypes.AddLaborRole
                or ExecutionOperationTypes.AddPosition
                or ExecutionOperationTypes.AssignAgileRoleInChapter
                or ExecutionOperationTypes.AssignAgileRoleInGuild
                or ExecutionOperationTypes.AssignAgileRoleInSquad
                or ExecutionOperationTypes.AssignAgileRoleInTribe
                or ExecutionOperationTypes.AssignIdentity
                or ExecutionOperationTypes.AssignOrganizationalPosition
                or ExecutionOperationTypes.AssignStructureRole
                or ExecutionOperationTypes.RemoveAdditionalLaborRole
                or ExecutionOperationTypes.RemoveAgileAssignmentInChapter
                or ExecutionOperationTypes.RemoveAgileAssignmentInGuild
                or ExecutionOperationTypes.RemoveAgileAssignmentInSquad
                or ExecutionOperationTypes.RemoveAgileAssignmentInTribe
                or ExecutionOperationTypes.RemoveContextualLaborRole
                or ExecutionOperationTypes.RemoveIdentityAssignment
                or ExecutionOperationTypes.RemoveLaborRole
                or ExecutionOperationTypes.RemoveOrganizationalAssignment
                or ExecutionOperationTypes.RemovePosition
                or ExecutionOperationTypes.RemoveStructureRole
                ? GovernedOperationRealtimeChangeKinds.ListComposition
                : GovernedOperationRealtimeChangeKinds.RowChanged
            : GovernedOperationRealtimeChangeKinds.OperationalState;
        change = changeKind switch
        {
            GovernedOperationRealtimeChangeKinds.ListComposition =>
                GovernedOperationRealtimeChangeDto.ListComposition(item.PublicIdentifier, entityType, entityPublicId),
            GovernedOperationRealtimeChangeKinds.RowChanged =>
                GovernedOperationRealtimeChangeDto.RowChanged(item.PublicIdentifier, entityType, entityPublicId),
            _ => GovernedOperationRealtimeChangeDto.OperationalState(item.PublicIdentifier, entityType, entityPublicId)
        };
        return true;
    }

    private static async Task<IReadOnlyDictionary<(string EntityType, long EntityId), Guid>> ResolveEntityPublicIdsAsync(
        IGovernedEntityStateQueryService states,
        IReadOnlyCollection<ExecutionQueueItemDto> items,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<(string EntityType, long EntityId), Guid>();
        var addressableItems = items
            .Where(item => item.EntityId.HasValue
                           && GovernedRealtimeEntityTypes.TryNormalize(item.EntityType, out _))
            .Select(item => new
            {
                Item = item,
                NormalizedEntityType = GovernedRealtimeEntityTypes.NormalizeRequired(item.EntityType)
            })
            .ToArray();
        foreach (var group in addressableItems
                     .GroupBy(item => item.NormalizedEntityType, StringComparer.OrdinalIgnoreCase))
        {
            var internalIds = group.Select(item => item.Item.EntityId!.Value).Distinct().ToArray();
            var resolved = await states.ResolvePublicIdsAsync(group.Key, internalIds, cancellationToken);
            if (resolved is null)
                continue;
            foreach (var item in group)
            {
                var internalId = item.Item.EntityId!.Value;
                if (resolved.TryGetValue(internalId, out var publicId))
                    result[(item.Item.EntityType, internalId)] = publicId;
            }
        }
        return result;
    }

    internal static IReadOnlyList<ExecutionQueueItemDto> SelectGovernedRealtimeItems(
        IReadOnlyCollection<ExecutionQueueItemDto> items)
    {
        // Cada hijo puede afectar otra entidad o tener su propio detalle abierto.
        // Publicar también los ancestros conserva sus resúmenes sin ocultar esos cambios.
        return items.DistinctBy(item => item.PublicIdentifier).ToArray();
    }
}
