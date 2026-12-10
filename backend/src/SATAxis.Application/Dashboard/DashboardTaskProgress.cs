namespace SATAxis.Application.Dashboard;

/// <summary>
/// Mantiene separados los dos flujos operativos que se presentan en el tablero.
/// </summary>
public sealed record DashboardTaskProgress(
    DashboardTaskPipeline AccessOperations,
    DashboardTaskPipeline ModelChanges
);
