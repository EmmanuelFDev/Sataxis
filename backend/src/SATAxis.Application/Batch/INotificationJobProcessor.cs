namespace SATAxis.Application.Batch;

/// <summary>
/// Caso de uso de notificación. El Worker entrega el comando y recibe un
/// resultado; SMTP, configuración y persistencia quedan fuera del proceso batch.
/// </summary>
public interface INotificationJobProcessor
{
    Task<NotificationJobResult> ProcessAsync(
        NotificationJobRequest request,
        CancellationToken cancellationToken = default
    );

}
