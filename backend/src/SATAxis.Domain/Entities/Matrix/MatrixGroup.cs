using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Catálogo de agrupaciones funcionales para matrices de seguridad.
/// </summary>
public sealed class MatrixGroup : PublicEntity
{
    public bool CreationPending { get; set; }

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
    /// Valor almacenado en SortOrder.
    /// </summary>
    public int SortOrder { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SecurityMatrix>? SecurityMatrices { get; private set; }

    [NotMapped]
    public bool DeletionPending { get; set; }

    [NotMapped]
    public Guid? DeletionTaskId { get; set; }
}
