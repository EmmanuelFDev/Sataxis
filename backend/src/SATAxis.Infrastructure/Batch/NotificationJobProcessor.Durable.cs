using System.Net.Mail;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Batch;

public sealed partial class NotificationJobProcessor
{
    private async Task<NotificationJobResult> ProcessDurableAsync(NotificationJobRequest request, CancellationToken ct)
    {
        var notification = await _db.Notifications.SingleOrDefaultAsync(x => x.PublicId == request.DeliveryId, ct)
            ?? throw new SataxisExecutionException("EMAIL_DELIVERY_NOT_FOUND", "No se encontró la entrega de correo solicitada.", false);
        if (notification.Status is "Sent" or "Suppressed")
        {
            await PersistCorrectiveAsync(notification, NotificationEmailPreparation.ReadContext(notification), ct);
            return DurableResult(notification, "La entrega ya tiene un resultado terminal.");
        }
        var queue = await _db.ExecutionQueueItems.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == notification.ExecutionQueueItemId, ct);
        if (queue is null || queue.JobType != ExecutionQueueTypes.Notification || queue.PublicId != request.ExecutionQueueItemPublicId
            || !OwnsLease(queue, request.WorkerName, request.Attempt))
            throw new SataxisExecutionException("EMAIL_RESERVATION_LOST", "El Worker ya no conserva la reserva de esta entrega de correo.", true);
        var settings = await ReadSettingsAsync(ct);
        var context = NotificationEmailPreparation.ReadContext(notification);
        // Un Sending de un intento anterior conserva aceptación posible, aun si la acción ya terminó.
        if (notification.Status == "Sending") notification.MayHaveBeenDelivered = true;
        if (!settings.Enabled || !await NotificationEmailPreparation.IsActionableAsync(_db, notification.EmailType, context, notification, ct))
        {
            notification.Status = "Suppressed";
            notification.LastAttemptOutcome = "Suppressed";
            notification.LastDeliveryErrorCode = settings.Enabled ? "EMAIL_ACTION_OBSOLETE" : "EMAIL_DISABLED";
            await _db.SaveChangesAsync(ct);
            await PersistCorrectiveAsync(notification, context, ct);
            return DurableResult(notification, "El correo se omitió porque el canal está deshabilitado o la acción dejó de estar vigente.");
        }
        if (string.IsNullOrWhiteSpace(settings.Host) || !NotificationEmailPreparation.IsValidAddress(notification.RecipientEmail))
        {
            notification.Status = "Failed";
            notification.LastAttemptOutcome = "ConfigurationFailed";
            notification.LastDeliveryErrorCode = string.IsNullOrWhiteSpace(settings.Host) ? "EMAIL_CONFIGURATION_MISSING" : "EMAIL_RECIPIENT_INVALID";
            await _db.SaveChangesAsync(ct);
            throw new SataxisExecutionException(notification.LastDeliveryErrorCode,
                "No se pudo enviar el correo: revise la configuración SMTP y el destinatario registrado.", false);
        }
        // Sending persistido tras una interrupción puede haber alcanzado al servidor SMTP.
        notification.Status = "Sending";
        notification.LastAttemptAt = DateTimeOffset.UtcNow;
        notification.LastAttemptOutcome = "Sending";
        notification.LastDeliveryErrorCode = "";
        await _db.SaveChangesAsync(ct);
        var accepted = false;
        var recorded = false;
        try
        {
            var currentLease = await _db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == queue.Id, ct);
            if (!OwnsLease(currentLease, request.WorkerName, request.Attempt))
                throw new SataxisExecutionException("EMAIL_RESERVATION_LOST", "La reserva de correo cambió antes del envío.", true);
            // Sending debe ser visible antes de esta última lectura: una cancelación concurrente
            // puede congelar al posible receptor; si ya cerró, evitamos enviar un pedido obsoleto.
            if (!await NotificationEmailPreparation.IsActionableAsync(_db, notification.EmailType, context, notification, ct))
            {
                notification.Status = "Suppressed"; notification.LastAttemptOutcome = "Suppressed";
                notification.LastDeliveryErrorCode = "EMAIL_ACTION_OBSOLETE";
                await _db.SaveChangesAsync(ct);
                await PersistCorrectiveAsync(notification, context, ct);
                return DurableResult(notification, "El pedido dejó de estar vigente antes de llamar al servidor SMTP.");
            }
            var prepared = request with
            {
                Channel = "Email", RecipientSysUserId = null,
                Variables = new Dictionary<string, string> { ["recipientEmail"] = notification.RecipientEmail }
            };
            var result = await DeliverAsync(prepared, new ComposedMessage(notification.Subject, notification.Body),
                settings with { Footer = "" }, ct);
            if (!result.Success)
                throw new SataxisExecutionException("EMAIL_CONFIGURATION_MISSING", "No se pudo entregar el correo con la configuración vigente.", false);
            accepted = true;
            notification.Status = "Sent";
            notification.SentAt = result.SentAt;
            notification.LastAttemptOutcome = "Accepted";
            await _db.SaveChangesAsync(ct);
            recorded = true;
            await PersistCorrectiveAsync(notification, context, ct);
            return DurableResult(notification, "El servidor SMTP aceptó el correo; esto no acredita su lectura ni su llegada al buzón.");
        }
        catch (SmtpException exception)
        {
            var retryable = (int)exception.StatusCode < 500;
            var knownConnectionFailure = exception.InnerException is SocketException socket
                && socket.SocketErrorCode is SocketError.ConnectionRefused or SocketError.HostNotFound or SocketError.NetworkUnreachable;
            notification.MayHaveBeenDelivered |= !knownConnectionFailure && exception.StatusCode == SmtpStatusCode.GeneralFailure;
            notification.Status = retryable && queue.Attempts < queue.MaxAttempts ? "RetryScheduled" : "Failed";
            notification.LastAttemptOutcome = notification.MayHaveBeenDelivered ? "Uncertain" : "Rejected";
            notification.LastDeliveryErrorCode = retryable ? "EMAIL_SMTP_TRANSIENT" : "EMAIL_SMTP_REJECTED";
            await SaveDeliveryFailureAsync(notification);
            throw new SataxisExecutionException(notification.LastDeliveryErrorCode,
                retryable ? "El envío de correo falló o quedó sin confirmación; se reintentará dentro del límite de la entrega. Puede existir un duplicado."
                    : "El servidor SMTP rechazó el correo. Revise la configuración y el destinatario.", retryable, innerException: exception);
        }
        catch (OperationCanceledException exception)
        {
            notification.MayHaveBeenDelivered = true;
            notification.Status = queue.Attempts < queue.MaxAttempts ? "RetryScheduled" : "Failed";
            notification.LastAttemptOutcome = "Uncertain";
            notification.LastDeliveryErrorCode = "EMAIL_SEND_INTERRUPTED";
            await SaveDeliveryFailureAsync(notification);
            if (!ct.IsCancellationRequested)
                throw new SataxisExecutionException("EMAIL_SEND_TIMEOUT",
                    "El servidor SMTP no confirmó el envío dentro del plazo. El reintento puede producir un duplicado.", true, innerException: exception);
            throw;
        }
        catch (DbUpdateException exception) when (accepted && !recorded)
        {
            notification.MayHaveBeenDelivered = true;
            notification.Status = queue.Attempts < queue.MaxAttempts ? "RetryScheduled" : "Failed";
            notification.LastAttemptOutcome = "Uncertain";
            notification.LastDeliveryErrorCode = "EMAIL_ACCEPTANCE_NOT_RECORDED";
            await SaveDeliveryFailureAsync(notification);
            throw new SataxisExecutionException("EMAIL_ACCEPTANCE_NOT_RECORDED",
                "SMTP pudo aceptar el correo, pero no se confirmó su registro. El reintento puede producir un duplicado.", true, innerException: exception);
        }
    }

    private Task PersistCorrectiveAsync(Notification notification, EmailDeliveryContext context, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await NotificationEmailPreparation.PrepareCorrectiveAsync(_db, notification, context, token);
            await _db.SaveChangesAsync(token);
        }, ct);

    private async Task SaveDeliveryFailureAsync(Notification notification)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await _db.SaveChangesAsync(timeout.Token); }
        catch (Exception exception) when (exception is DbUpdateException or OperationCanceledException)
        {
            // Sending ya quedó guardado antes de SMTP: una recuperación lo trata como incierto.
            // No registrar el cuerpo del correo, direcciones ni excepciones que puedan contener secretos.
        }
    }

    private static bool OwnsLease(ExecutionQueueItem item, string worker, int attempt)
        => item.Status == ExecutionQueueStatuses.Running && item.LockedUntil > DateTimeOffset.UtcNow
            && !item.CancelRequested && !item.PauseRequested && !string.IsNullOrWhiteSpace(worker)
            && item.LockedByWorkerName == worker && item.Attempts == attempt && attempt > 0;

    private static NotificationJobResult DurableResult(Notification notification, string message)
        => new(true, notification.Id, notification.Channel, notification.Subject, notification.Status, notification.SentAt, message);
}
