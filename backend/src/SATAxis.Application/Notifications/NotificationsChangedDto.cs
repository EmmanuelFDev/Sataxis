namespace SATAxis.Application.Notifications;

/// <summary>
/// Señal sin datos personales que despierta la reconciliación HTTP del centro
/// de notificaciones. El cursor sólo permite descartar entregas repetidas.
/// </summary>
public sealed record NotificationsChangedDto(long Cursor);
