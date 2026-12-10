using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Decisión de aprobación aplicada a una matriz o versión.
/// </summary>
public sealed class SecurityMatrixApproval : BaseEntity
{
    /// <summary>
    /// Identificador asociado a SecurityMatrix.
    /// </summary>
    public long SecurityMatrixId { get; set; }
    /// <summary>
    /// Identificador asociado a SecurityMatrixVersion.
    /// </summary>
    public long SecurityMatrixVersionId { get; set; }
    /// <summary>
    /// Identificador asociado a Approver.
    /// </summary>
    public long ApproverSysUserId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Decisi.
    /// </summary>
    public string Decision { get; set; } = "Approved";
    /// <summary>
    /// Valor almacenado en Comment.
    /// </summary>
    public string Comment { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Decided.
    /// </summary>
    public DateTimeOffset DecidedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public SecurityMatrix? SecurityMatrix { get; private set; }

    [JsonIgnore]
    public SecurityMatrixVersion? SecurityMatrixVersion { get; private set; }

    [JsonIgnore]
    public SysUser? ApproverSysUser { get; private set; }
}
