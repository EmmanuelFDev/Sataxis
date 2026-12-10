using System.Text.Json.Serialization;

namespace SATAxis.Application.Notifications;

/// <summary>Hecho organizativo y frontera técnica; no autoriza operaciones de acceso.</summary>
public sealed record OrganizationalNoticeContext(
    int Version, string Action, long PersonId, string PersonName,
    long AssignmentId, OrganizationalNoticePosition? Origin, OrganizationalNoticePosition? Destination,
    DateTimeOffset EffectiveAt, bool Automatic, long? RequesterId, long? OriginalRequesterId,
    Guid? RequestId, long? MovementId = null, string? Description = null, long? RelatedRequesterId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RestoredReturnAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RestoredValidTo = null)
{
    public const string Kind = "OrganizationalEvent";
    public const string SourceType = "Organization";
    public const string PayloadKey = "organizationalNotice";
    public const string ProposalPayloadKey = "organizationalNoticeProposal";
    public const string MovementStartedTitle = "Traslado de Unidad–Posición iniciado";
    public const string ReturnStartedTitle = "Retorno a Unidad–Posición iniciado";
    public bool IsCancellation => Action is "CancelAssignment" or "CancelMovement" or "CancelReturn" or "CancelClosure";
    public string AccessLabel => Action switch
    {
        "Move" => "del traslado", "Return" => "del retorno", "Assignment" => "de la asignación",
        "Primary" => "del cambio de posición principal", "Close" => "de la finalización",
        "Expire" => "del vencimiento", _ => "de la cancelación"
    };
    public string ReviewTitle => "Revisión de accesos por " + (Action switch
    {
        "Assignment" => "asignación de Unidad–Posición", "Move" => "traslado", "Return" => "retorno",
        "Primary" => "cambio de asignación principal", "Close" => "finalización de asignación", "Expire" => "vencimiento de asignación",
        "CancelAssignment" => "cancelación de asignación programada", "CancelMovement" => "cancelación de traslado programado",
        "CancelReturn" => "cancelación de retorno programado", "CancelClosure" => "cancelación de finalización programada",
        _ => "cambio organizativo"
    });
    public string ScheduledTitle => WithPerson(Action switch
    {
        "Assignment" => "Asignación de Unidad–Posición programada", "Close" => "Finalización de asignación de Unidad–Posición programada",
        "Move" => "Traslado de Unidad–Posición programado", "Return" => "Retorno a Unidad–Posición programado",
        "Primary" => "Cambio de asignación principal programado", _ => Label
    });
    public string Label => Action switch
    {
        "Assignment" => "Asignación",
        "Move" => "Traslado",
        "Return" => "Retorno",
        "Primary" => "Cambio de posición principal",
        "Close" => "Finalización de asignación",
        "Expire" => "Vencimiento de asignación",
        "CancelAssignment" => "Cancelación de asignación programada",
        "CancelMovement" => "Cancelación de traslado programado",
        "CancelReturn" => "Cancelación de retorno programado",
        "CancelClosure" => "Cancelación de finalización programada",
        "SupersededReturn" => "Retorno solicitado sin efecto",
        "ExpiredMovement" => "Traslado no aplicado: período vencido",
        _ => throw new InvalidOperationException("El evento organizativo no tiene una acción válida.")
    };
    public string EffectiveTitle => WithPerson(Action switch
    {
        "Assignment" => "Asignación de Unidad–Posición vigente",
        "Move" => MovementStartedTitle,
        "Return" => ReturnStartedTitle,
        "Primary" => "Cambio de asignación principal aplicado",
        "Close" => "Asignación de Unidad–Posición finalizada",
        "Expire" => "Asignación de Unidad–Posición vencida",
        "CancelAssignment" => "Asignación programada de Unidad–Posición cancelada",
        "CancelMovement" => "Traslado programado cancelado",
        "CancelReturn" => "Retorno programado cancelado",
        "CancelClosure" => "Finalización programada de asignación cancelada",
        "SupersededReturn" => "Solicitud de retorno sin efecto",
        "ExpiredMovement" => "Traslado no aplicado por período vencido",
        _ => Label
    });
    private string WithPerson(string title) => NotificationEventTitles.Suffix(title, ": " + NotificationEventTitles.Text(PersonName, 120));
}

public sealed record OrganizationalNoticePosition(long PairId, long UnitId, string UnitName,
    long PositionId, string PositionName);
