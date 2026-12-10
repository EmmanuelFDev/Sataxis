using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Notifications;

public sealed class OperationNotificationRequest
{
    [Required(ErrorMessage = "Indicá las tareas cuyo resultado querés consultar.")]
    [MinLength(1, ErrorMessage = "Indicá al menos una tarea.")]
    [MaxLength(500, ErrorMessage = "Se pueden consultar hasta 500 tareas por solicitud.")]
    public Guid[] TaskIds { get; init; } = [];
    public DateTimeOffset ReceivedAfter { get; init; }
}
