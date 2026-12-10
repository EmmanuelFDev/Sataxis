using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Definición principal de una matriz de accesos para un alcance organizativo o tecnológico.
/// </summary>
public sealed class SecurityMatrix : PublicEntity
{
    /// <summary>Reserva de alta sin versión disponible hasta confirmar la propuesta.</summary>
    public bool CreationPending { get; set; }

    /// <summary>
    /// Identificador interno del Grupo de Matrices asociado.
    /// </summary>
    public long MatrixGroupId { get; set; }
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Matrix.
    /// </summary>
    public string MatrixType { get; set; } = "ByUser";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = SecurityMatrixStatuses.Draft;
    /// <summary>
    /// Identificador opcional de la Plataforma Técnica asociada.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Application.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a OrganizationUnit.
    /// </summary>
    public long? OrganizationUnitId { get; set; }
    /// <summary>
    /// Identificador de la Persona responsable de negocio de la matriz.
    /// </summary>
    public long? OwnerPersonId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a CurrentVersion.
    /// </summary>
    public long? CurrentVersionId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a PublishedVersion.
    /// </summary>
    public long? PublishedVersionId { get; set; }
    /// <summary>
    /// Valor almacenado en EffectiveFrom.
    /// </summary>
    public DateTimeOffset? EffectiveFrom { get; set; }
    /// <summary>
    /// Valor almacenado en EffectiveTo.
    /// </summary>
    public DateTimeOffset? EffectiveTo { get; set; }
    /// <summary>
    /// Indica si se cumple la condición Baseline.
    /// </summary>
    public bool IsBaseline { get; set; }
    /// <summary>
    /// Notas adicionales asociadas a la entidad.
    /// </summary>
    public string Notes { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MatrixGroup? MatrixGroup { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnit? OrganizationUnit { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? OwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrixVersion? CurrentVersion { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrixVersion? PublishedVersion { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SecurityMatrixVersion>? Versions { get; private set; }

    [JsonIgnore]
    public ICollection<SecurityMatrixApproval>? Approvals { get; private set; }

    [NotMapped]
    public bool DeletionPending { get; set; }

    [NotMapped]
    public Guid? DeletionTaskId { get; set; }
}
