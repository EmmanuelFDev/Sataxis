namespace SATAxis.Application.Batch;

public sealed record NotificationJobResult(
    bool Success,
    long NotificationId,
    string Channel,
    string Subject,
    string Status,
    DateTimeOffset? SentAt,
    string Message
);
