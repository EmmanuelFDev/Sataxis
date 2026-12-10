namespace SATAxis.Application.DynamicQueries;

public sealed class NotificationDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? RecipientSysUserId { get; init; }
    public string Channel { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? SentAt { get; init; }
    public string SourceEntityType { get; init; } = string.Empty;
}
