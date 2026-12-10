using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Cuenta existente en una Plataforma Técnica. Sus Aplicaciones se relacionan mediante ApplicationConnectorAccountRecipient.
/// </summary>
public sealed class Account : PublicEntity
{
    /// <summary>
    /// Identificador opcional asociado a Person.
    /// </summary>
    public long? PersonId { get; set; }

    /// <summary>Selección opcional de la Cuenta principal de la Persona; nunca se infiere.</summary>
    public bool IsMainAccount { get; set; }

    /// <summary>Cambia con la identidad real o selección, incluso si luego se vuelve al valor anterior.
    /// El mantenimiento acreditado del mismo objeto externo conserva esta revisión.</summary>
    public Guid IdentityRevision { get; set; } = Guid.NewGuid();
    /// <summary>
    /// Identificador obligatorio de la Plataforma Técnica que contiene la cuenta.
    /// </summary>
    public long TechnicalPlatformId { get; set; }
    /// <summary>
    /// Nombre de usuario de la cuenta en el sistema externo.
    /// </summary>
    public string Username { get; set; } = string.Empty;
    /// <summary>
    /// Nombre normalizado utilizado únicamente para detectar posibles duplicaciones.
    /// No constituye una clave única de la Cuenta.
    /// </summary>
    public string NormalizedUsername { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Domain.
    /// </summary>
    public string? Domain { get; set; }
    /// <summary>
    /// Tipo asociado a Account.
    /// </summary>
    public string AccountType { get; set; } = "Named";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>
    /// Fecha y hora del último inicio de sesión registrado.
    /// </summary>
    public DateTimeOffset? LastLoginAt { get; set; }
    /// <summary>
    /// Fecha y hora de creación de la cuenta en la plataforma de origen.
    /// </summary>
    public DateTimeOffset? CreatedOnPlatformAt { get; set; }
    /// <summary>
    /// Fecha y hora de vencimiento.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }
    /// <summary>
    /// Indica si la cuenta posee privilegios elevados.
    /// </summary>
    public bool IsPrivileged { get; set; }
    /// <summary>
    /// Origen de los datos de la entidad.
    /// </summary>
    public string Source { get; set; } = "Manual";
    /// <summary>
    /// Notas adicionales asociadas a la entidad.
    /// </summary>
    public string Notes { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AccountTechnicalConnection>? AccountTechnicalConnections { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AccountTechnicalPermissionAssignment>? TechnicalPermissionAssignments { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AccountTechnicalRoleAssignment>? TechnicalRoleAssignments { get; private set; }

    public void NormalizeUsername()
    {
        Username = Username.Trim();
        NormalizedUsername = Username.ToUpperInvariant();
    }
}
