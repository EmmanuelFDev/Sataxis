namespace SATAxis.Application.Notifications;

public sealed record NotificationContextDto(
    string Operation, string Resource, string RequestedBy, string RequestReason,
    string Observations, IReadOnlyList<NotificationChangeDto> Changes, string? EventSummary = null)
{
    public string ResourceType { get; init; } = "";
    /// <summary>El aviso conserva sólo datos públicos; la ausencia de Motivo no afirma que la operación carezca de él.</summary>
    public bool IsPublicEventSnapshot { get; init; }
    public NotificationResourceLinkDto? PrimaryResource { get; init; }
    public IReadOnlyList<NotificationResourcePartDto> ResourceParts { get; init; } = [];
    public string? RequestedEffect { get; init; }
    public string? OperationReasonAuthor { get; init; }
    public string? OperationReasonInitiator { get; init; }
    public NotificationTaskActorsDto? TaskActors { get; init; }
    public string ChangePresentation { get; init; } = NotificationChangePresentations.Comparison;
    public NotificationEventSummaryDto? Event { get; init; }
    /// <summary>El contenido describe las entradas de un comando, no un cambio en las entidades del alcance.</summary>
    public bool IsRequestedScope { get; init; }
}

public sealed record NotificationTaskActorsDto(
    NotificationTaskActorDto? Requester, NotificationTaskActorDto? Initiator, NotificationTaskActorDto? ReasonAuthor);

public sealed record NotificationTaskActorDto(Guid? UserId, string Username, string PersonName, bool IsSystem = false)
{
    public string? AccountDisplayName { get; init; }
}

public static class NotificationChangePresentations
{
    public const string Comparison = "Comparison";
    public const string Removal = "Removal";
    public const string Values = "Values";
}
