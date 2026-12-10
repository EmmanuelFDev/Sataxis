namespace SATAxis.Application.Notifications;

public sealed record NotificationResourcePartDto(
    string ResourceType, string Resource, NotificationResourceLinkDto? Link);
