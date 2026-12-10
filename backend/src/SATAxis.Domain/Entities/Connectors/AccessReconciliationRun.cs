using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Ejecución auditable de la comparación entre accesos esperados y accesos detectados.
/// Agrupa los resultados individuales, sus totales y el origen de la evidencia comparada.
/// </summary>
public sealed class AccessReconciliationRun : PublicEntity
{
    /// <summary>
    /// Número legible que identifica la ejecución de reconciliación.
    /// </summary>
    public string RunNumber { get; set; } = string.Empty;
    /// <summary>
    /// Matriz de seguridad utilizada como definición de acceso esperado, cuando corresponde.
    /// </summary>
    public long? SecurityMatrixId { get; set; }
    /// <summary>
    /// Versión concreta de la matriz empleada para mantener reproducible la comparación.
    /// </summary>
    public long? SecurityMatrixVersionId { get; set; }
    /// <summary>
    /// Ejecución de conector que aportó la evidencia de acceso detectado, cuando corresponde.
    /// </summary>
    public long? ConnectorRunId { get; set; }
    /// <summary>
    /// Estado operativo de la reconciliación, por ejemplo pendiente, en ejecución o completada.
    /// </summary>
    public string Status { get; set; } = "Pending";
    /// <summary>
    /// Momento en que comenzó la reconciliación.
    /// </summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Momento en que finalizó la reconciliación; permanece nulo mientras no haya terminado.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>
    /// Cantidad total de accesos incluidos en la comparación.
    /// </summary>
    public int TotalComparedAccesses { get; set; }
    /// <summary>
    /// Cantidad de accesos detectados que coincidieron con el acceso esperado.
    /// </summary>
    public int MatchingAccesses { get; set; }
    /// <summary>
    /// Cantidad de accesos faltantes, excesivos o diferentes respecto del acceso esperado.
    /// </summary>
    public int NonMatchingAccesses { get; set; }
    /// <summary>
    /// Cantidad de desviaciones generadas a partir de los resultados de la reconciliación.
    /// </summary>
    public int DeviationCount { get; set; }
    /// <summary>
    /// Resumen funcional o técnico del resultado global de la ejecución.
    /// </summary>
    public string Summary { get; set; } = string.Empty;

    [JsonIgnore]
    public SecurityMatrix? SecurityMatrix { get; private set; }

    [JsonIgnore]
    public SecurityMatrixVersion? SecurityMatrixVersion { get; private set; }

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }

    [JsonIgnore]
    public ICollection<AccessReconciliationResult>? Results { get; private set; }

    [JsonIgnore]
    public ICollection<AccessDeviation>? AccessDeviations { get; private set; }
}
