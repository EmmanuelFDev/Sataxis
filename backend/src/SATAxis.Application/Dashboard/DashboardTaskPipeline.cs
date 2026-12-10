namespace SATAxis.Application.Dashboard;

/// <summary>
/// Distribución ejecutiva de tareas para un período del tablero.
/// </summary>
public sealed record DashboardTaskPipeline(
    long Total,
    long Pending,
    long Running,
    long Verifying,
    long Completed,
    long Failed,
    long CancelledOrRejected,
    int CompletionPercentage
);
