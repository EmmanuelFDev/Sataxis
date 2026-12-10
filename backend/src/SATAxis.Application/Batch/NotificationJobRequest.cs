namespace SATAxis.Application.Batch;

public sealed record NotificationJobRequest(
    string Channel,
    string TemplateKey,
    string Subject,
    string Body,
    string SourceEntityType,
    long? SourceEntityId,
    long? RecipientSysUserId,
    IReadOnlyDictionary<string, string> Variables,
    Guid? DeliveryId = null,
    string WorkerName = "",
    Guid? ExecutionQueueItemPublicId = null,
    int Attempt = 0
);
