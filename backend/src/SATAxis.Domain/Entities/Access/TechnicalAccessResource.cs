using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Recurso técnico de una conexión sobre el cual se define o identifica un acceso.
/// </summary>
public sealed class TechnicalAccessResource : PublicEntity
{
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Identificador de la Conexión Técnica que contiene el recurso técnico.
    /// </summary>
    public long TechnicalConnectionId { get; set; }
    /// <summary>
    /// Identificador opcional de la aplicación que expone el recurso técnico.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Identificador opcional del recurso técnico de acceso superior.
    /// </summary>
    public long? ParentTechnicalAccessResourceId { get; set; }
    /// <summary>
    /// Tipo canónico y controlado del recurso técnico de acceso.
    /// </summary>
    public string ResourceType { get; set; } = TechnicalAccessResourceTypes.Function;
    /// <summary>
    /// Referencia externa amigable utilizada para descubrir o administrar el recurso.
    /// </summary>
    public string ExternalReference { get; set; } = string.Empty;
    /// <summary>
    /// Tipo del identificador externo utilizado por la plataforma.
    /// </summary>
    public string ExternalReferenceType { get; set; } = string.Empty;
    /// <summary>
    /// Ámbito externo donde la referencia identifica de forma unívoca al recurso.
    /// </summary>
    private string? _externalScope;
    public string? ExternalScope
    {
        get => _externalScope;
        set => _externalScope = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
    /// <summary>
    /// Ruta o ubicación técnica opcional del recurso dentro de la plataforma.
    /// </summary>
    public string? ResourcePath { get; set; }
    /// <summary>
    /// Identificador estable resuelto por SATAxis en la plataforma externa.
    /// </summary>
    public string ResolvedExternalReference { get; set; } = string.Empty;
    /// <summary>
    /// Tipo del identificador externo estable resuelto por SATAxis.
    /// </summary>
    public string ResolvedExternalReferenceType { get; set; } = string.Empty;
    /// <summary>
    /// Ruta técnica observada al resolver la identidad externa.
    /// </summary>
    public string? ResolvedResourcePath { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalConnection? TechnicalConnection { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalAccessResource? ParentTechnicalAccessResource { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalAccessResource>? ChildTechnicalAccessResources { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRole>? TechnicalRoles { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalPermission>? TechnicalPermissions { get; private set; }
}
