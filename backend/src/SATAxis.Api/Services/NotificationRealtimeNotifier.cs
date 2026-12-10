using Microsoft.AspNetCore.SignalR;
using SATAxis.Api.Hubs;
using SATAxis.Application.Notifications;

namespace SATAxis.Api.Services;

/// <summary>
/// Publica únicamente una señal de invalidación. Los datos personales siguen
/// obteniéndose por los endpoints autorizados del centro de notificaciones.
/// </summary>
public sealed class NotificationRealtimeNotifier
{
    private readonly IHubContext<GovernedOperationsHub> _hub;
    private readonly ILogger<NotificationRealtimeNotifier> _logger;
    private long _cursor = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public NotificationRealtimeNotifier(
        IHubContext<GovernedOperationsHub> hub,
        ILogger<NotificationRealtimeNotifier> logger)
    {
        _hub = hub;
        _logger = logger;
    }

    public async Task PublishAsync(CancellationToken cancellationToken = default)
    {
        var cursor = Interlocked.Increment(ref _cursor);
        try
        {
            await _hub.Clients.Group(GovernedOperationsHub.GroupName).SendAsync(
                "notificationsChanged",
                new NotificationsChangedDto(cursor),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Se canceló la publicación del aviso de cambio de notificaciones.");
        }
        catch (Exception ex)
        {
            // La mutación ya fue confirmada. El canal auxiliar nunca modifica
            // el resultado de la operación HTTP que la originó.
            _logger.LogWarning(ex, "No se pudo publicar el aviso de cambio de notificaciones.");
        }
    }
}
