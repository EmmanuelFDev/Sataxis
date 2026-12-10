using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Incumplimiento concreto de una regla SoD para una persona o cuenta.
/// </summary>
public sealed class SoDViolation : PublicEntity
{
    /// <summary>
    /// Regla de segregación de funciones incumplida.
    /// </summary>
    public long SoDRuleId { get; set; }
    /// <summary>
    /// Persona que concentra los accesos incompatibles, cuando fue identificada.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Cuenta que concentra los accesos incompatibles, cuando corresponde.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Plataforma Técnica donde se detectó el incumplimiento.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación de negocio afectada, cuando corresponde.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Estado del análisis y resolución del incumplimiento.
    /// </summary>
    public string Status { get; set; } = "Open";
    /// <summary>
    /// Severidad resultante de la regla incumplida.
    /// </summary>
    public string Severity { get; set; } = "High";
    /// <summary>
    /// Evidencia y contexto que explican la combinación detectada.
    /// </summary>
    public string Details { get; set; } = string.Empty;
    /// <summary>
    /// Desvío de acceso gobernado creado para tratar el incumplimiento.
    /// </summary>
    public long? AccessDeviationId { get; set; }
    /// <summary>
    /// Momento en que se detectó el incumplimiento.
    /// </summary>
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public SoDRule? SoDRule { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore]
    public AccessDeviation? AccessDeviation { get; private set; }
}
