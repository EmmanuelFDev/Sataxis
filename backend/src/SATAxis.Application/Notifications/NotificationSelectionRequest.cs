namespace SATAxis.Application.Notifications;

/// <summary>Alcance estable de una selección de notificaciones, independiente de su paginación.</summary>
public class NotificationSelectionRequest
{
    public string? Search { get; set; }
    public string Read { get; set; } = "All";
    public string? Kind { get; set; }
    public string? Severity { get; set; }
    public bool Archived { get; set; }
    public bool RequiresAction { get; set; }
}
