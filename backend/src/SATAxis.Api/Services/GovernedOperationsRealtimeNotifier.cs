using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.SignalR;
using SATAxis.Api.Hubs;
using SATAxis.Application.Abstractions;

namespace SATAxis.Api.Services;

public sealed class GovernedOperationsRealtimeNotifier
{
    private readonly IHubContext<GovernedOperationsHub> _hub;
    private readonly ILogger<GovernedOperationsRealtimeNotifier> _logger;
    private readonly NotificationRealtimeNotifier? _notifications;
    private readonly GovernedOperationsRealtimeConnections? _connections;
    private readonly IServiceScopeFactory? _services;

    public GovernedOperationsRealtimeNotifier(
        IHubContext<GovernedOperationsHub> hub,
        ILogger<GovernedOperationsRealtimeNotifier> logger,
        NotificationRealtimeNotifier? notifications = null,
        GovernedOperationsRealtimeConnections? connections = null,
        IServiceScopeFactory? services = null
    )
    {
        _hub = hub;
        _logger = logger;
        _notifications = notifications;
        _connections = connections;
        _services = services;
    }

    public Task PublishAsync(
        GovernedOperationRealtimeChangeDto change,
        CancellationToken cancellationToken = default
    ) => PublishAsync([change], cancellationToken);

    public Task PublishRowChangedAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default
    ) => PublishAsync(
        GovernedOperationRealtimeChangeDto.RowChanged(entityType, entityId),
        cancellationToken);

    public Task PublishListCompositionAsync(
        string entityType,
        Guid? entityId = null,
        CancellationToken cancellationToken = default
    ) => PublishAsync(
        GovernedOperationRealtimeChangeDto.ListComposition(entityType, entityId),
        cancellationToken);

    public async Task PublishAsync(
        IReadOnlyCollection<GovernedOperationRealtimeChangeDto> changes,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var distinctChanges = changes
                .DistinctBy(change => (
                    change.OperationId,
                    change.EntityType,
                    change.EntityId,
                    change.ChangeKind))
                .ToArray();
            if (distinctChanges.Length == 0)
                throw new ArgumentException("Debe publicar al menos un cambio gobernado.", nameof(changes));
            await PublishAuthorizedAsync(distinctChanges, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Se canceló la publicación del aviso de cambio gobernado.");
        }
        catch (Exception ex)
        {
            // La mutación ya fue confirmada. Un canal auxiliar no puede cambiar su resultado HTTP.
            _logger.LogWarning(ex, "No se pudo publicar el aviso de cambio gobernado.");
        }

        // Una mutación gobernada puede crear o resolver una aprobación. Se usa
        // el evento específico para que el cliente actualice sólo el dominio de
        // notificaciones; no se transportan datos personales por SignalR.
        if (_notifications is not null)
        {
            await _notifications.PublishAsync(cancellationToken);
        }
    }

    private async Task PublishAuthorizedAsync(GovernedOperationRealtimeChangeDto[] changes, CancellationToken ct)
    {
        var connections = _connections?.Snapshot();
        if (connections is not { Count: > 0 } || _services is null) return;

        using var scope = _services.CreateScope();
        var evaluator = scope.ServiceProvider.GetRequiredService<IResourcePermissionEvaluator>();
        foreach (var session in connections.GroupBy(connection => (connection.Actor.SysUserPublicId,
            connection.Actor.DirectoryAuthorizationSessionId, connection.Actor.DirectoryAuthorizationRevision,
            Roles: string.Join("\n", connection.Actor.Roles.Order(StringComparer.Ordinal)),
            Groups: connection.Actor.DirectoryAuthorizationSessionId.HasValue ? string.Empty
                : string.Join("\n", connection.Actor.ExternalGroupAccountNames.Order(StringComparer.OrdinalIgnoreCase)))))
        {
            var actor = session.First().Actor;
            var grants = await evaluator.ReadForSessionAsync(actor, ct);
            var canReadTask = grants.Contains(ChangeTaskPermissions.Read, StringComparer.Ordinal)
                || grants.Contains(WorkerPermissions.Read, StringComparer.Ordinal);
            var filtered = changes.Where(change => GovernedResourceVisibility.CanRead(change.EntityType, grants, actor.Roles))
                .Select(change => change.EntityType is "CertificationCampaign" or "CertificationCampaignRun"
                    || GovernedResourceVisibility.ReadPermission(change.EntityType) is null
                    || !canReadTask && change.EntityId is null
                        ? GovernedOperationRealtimeChangeDto.ListComposition(change.EntityType)
                        : canReadTask ? change : change.WithoutOperationReference())
                .Distinct().ToArray();
            if (filtered.Length == 0) continue;

            foreach (var connection in session)
                await connection.SendAsync(cursor => _hub.Clients.Client(connection.Id).SendAsync("governedOperationsDelta",
                    new GovernedOperationsDeltaDto(cursor, filtered) { StreamId = connection.StreamId }, ct), ct);
        }
    }
}
