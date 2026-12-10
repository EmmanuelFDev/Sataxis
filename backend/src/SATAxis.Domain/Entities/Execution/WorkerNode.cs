using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Instancia de worker registrada con estado, capacidad y latido.
/// </summary>
public sealed class WorkerNode : BaseEntity
{
    /// <summary>
    /// Nombre asociado a Worker.
    /// </summary>
    public string WorkerName { get; set; } = string.Empty;
    /// <summary>
    /// Nombre asociado a Machine.
    /// </summary>
    public string MachineName { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a ServiceVersi.
    /// </summary>
    public string ServiceVersion { get; set; } = string.Empty;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Idle";
    /// <summary>
    /// Valor almacenado en ConfiguredThreads.
    /// </summary>
    public int ConfiguredThreads { get; set; }
    /// <summary>
    /// Valor almacenado en ActiveThreads.
    /// </summary>
    public int ActiveThreads { get; set; }
    /// <summary>
    /// Fecha y hora asociada a ConfigVersi.
    /// </summary>
    public long ConfigVersion { get; set; }
    /// <summary>
    /// Fecha y hora asociada a LastHeartbeat.
    /// </summary>
    public DateTimeOffset LastHeartbeatAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Started.
    /// </summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Representación JSON de Details.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";
}
