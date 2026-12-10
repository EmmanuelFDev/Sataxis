using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Versión controlada de una matriz con vigencia, estado y posible versión precedente.
/// </summary>
public sealed class SecurityMatrixVersion : PublicEntity
{
    /// <summary>
    /// Identificador asociado a SecurityMatrix.
    /// </summary>
    public long SecurityMatrixId { get; set; }
    /// <summary>
    /// Valor almacenado en VersionNumber.
    /// </summary>
    public int VersionNumber { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = SecurityMatrixVersionStatuses.Draft;
    /// <summary>
    /// Identificador opcional asociado a CreatedFromVersion.
    /// </summary>
    public long? CreatedFromVersionId { get; set; }
    /// <summary>
    /// Valor almacenado en ChangeSummary.
    /// </summary>
    public string ChangeSummary { get; set; } = string.Empty;
    /// <summary>Cabecera del borrador; no modifica la definición efectiva hasta publicar.</summary>
    [JsonIgnore]
    public string DefinitionJson { get; set; } = string.Empty;
    /// <summary>
    /// Cantidad asociada a Row.
    /// </summary>
    public int RowCount { get; set; }
    /// <summary>
    /// Indica si la entidad tiene h.
    /// </summary>
    public string Hash { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Submitted.
    /// </summary>
    public DateTimeOffset? SubmittedAt { get; set; }
    /// <summary>
    /// Identificador opcional del Usuario del Sistema que envió la versión a aprobación.
    /// </summary>
    public long? SubmittedBySysUserId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Approved.
    /// </summary>
    public DateTimeOffset? ApprovedAt { get; set; }
    /// <summary>
    /// Identificador opcional del Usuario del Sistema que aprobó la versión.
    /// </summary>
    public long? ApprovedBySysUserId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Published.
    /// </summary>
    public DateTimeOffset? PublishedAt { get; set; }
    /// <summary>
    /// Identificador opcional del Usuario del Sistema que publicó la versión.
    /// </summary>
    public long? PublishedBySysUserId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrix? SecurityMatrix { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrixVersion? CreatedFromVersion { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SecurityMatrixVersion>? DerivedVersions { get; private set; }

    [JsonIgnore]
    public SysUser? SubmittedBySysUser { get; private set; }

    [JsonIgnore]
    public SysUser? ApprovedBySysUser { get; private set; }

    [JsonIgnore]
    public SysUser? PublishedBySysUser { get; private set; }

    [JsonIgnore]
    public ICollection<SecurityMatrixRow>? Rows { get; private set; }

    [JsonIgnore]
    public ICollection<SecurityMatrixApproval>? Approvals { get; private set; }
}
