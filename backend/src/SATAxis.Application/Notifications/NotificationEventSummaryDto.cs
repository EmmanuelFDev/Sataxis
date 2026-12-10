namespace SATAxis.Application.Notifications;

/// <summary>Información básica del evento, separada del detalle y de sus fotografías completas.</summary>
public sealed record NotificationEventSummaryDto(
    string Operation, string Resource, IReadOnlyList<NotificationEventFactDto> Facts,
    NotificationResourceLinkDto? PrimaryResource = null, string Outcome = "");
