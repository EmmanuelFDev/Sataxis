using System.Text.Json;
using SATAxis.Application.Batch;
using SATAxis.Domain.Entities;

namespace SATAxis.Worker.QueueProcessing;

public sealed class NotificationQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly INotificationJobProcessor _processor;

    public NotificationQueueJobHandler(
        INotificationJobProcessor processor
    )
    {
        _processor = processor;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, ExecutionQueueTypes.Notification, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        await context.UpdateProgressAsync(15, 1, 4, "Preparando notificación", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var variables = ParseVariables(context.Payload.Raw);
        variables["JobType"] = context.Item.JobType;
        variables["QueueName"] = context.Item.QueueName;
        variables["ExecutionQueueItemId"] = context.Item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var sourceEntityId = context.Payload.GetLong("sourceEntityId");
        var recipientSysUserId = context.Payload.GetLong("recipientSysUserId");
        var request = new NotificationJobRequest(
            Channel: context.Payload.GetString("channel", "InApp"),
            TemplateKey: context.Payload.GetString("templateKey", context.Payload.GetString("template", "notification")),
            Subject: context.Payload.GetString("subject", "Notificación SATAxis"),
            Body: context.Payload.GetString("body", context.Payload.GetString("message", "Evento operativo SATAxis.")),
            SourceEntityType: context.Payload.GetString("sourceEntityType", context.Item.EntityType),
            SourceEntityId: sourceEntityId > 0 ? sourceEntityId : context.Item.EntityId,
            RecipientSysUserId: recipientSysUserId > 0 ? recipientSysUserId : null,
            Variables: variables,
            DeliveryId: Guid.TryParse(context.Payload.GetString("deliveryId", ""), out var deliveryId) ? deliveryId : null,
            WorkerName: context.Item.LockedByWorkerName,
            ExecutionQueueItemPublicId: context.Item.PublicId,
            Attempt: context.Item.Attempts);

        await context.UpdateProgressAsync(45, 2, 4, "Aplicando plantilla y resolviendo destinatarios", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var result = await _processor.ProcessAsync(request, cancellationToken);

        return result;
    }

    private static Dictionary<string, string> ParseVariables(
        string raw
    )
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }
            foreach (var property in document.RootElement.EnumerateObject())
            {
                result[property.Name] = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.ToString();
            }
        }
        catch (JsonException)
        {
            // El dispatcher ya valida el JSON; se conserva una protección adicional.
        }
        return result;
    }
}
