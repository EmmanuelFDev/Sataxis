using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Fila que expresa una combinación autorizada o esperada de sujeto, organización y acceso.
/// </summary>
public sealed class SecurityMatrixRow : BaseEntity
{
    /// <summary>
    /// Identificador asociado a SecurityMatrixVersion.
    /// </summary>
    public long SecurityMatrixVersionId { get; set; }
    /// <summary>
    /// Valor almacenado en RowNumber.
    /// </summary>
    public int RowNumber { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Person.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Account.
    /// </summary>
    public long? AccountId { get; set; }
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
    /// Identificador opcional asociado a Position.
    /// </summary>
    public long? PositionId { get; set; }
    /// <summary>
    /// Identificador opcional del recurso técnico de acceso representado por la fila.
    /// </summary>
    public long? TechnicalAccessResourceId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Role.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a TechnicalPermission.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Tipo asociado a ExpectedAccess.
    /// </summary>
    public string ExpectedAccessType { get; set; } = "Allowed";
    /// <summary>
    /// Fecha y hora desde la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidFrom { get; set; }
    /// <summary>
    /// Fecha y hora hasta la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>
    /// Valor almacenado en SourceFile.
    /// </summary>
    public string SourceFile { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en SourceSheet.
    /// </summary>
    public string SourceSheet { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en MatrixPattern.
    /// </summary>
    public string MatrixPattern { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de DynamicValues.
    /// </summary>
    public string DynamicValuesJson { get; set; } = "{}";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore]
    public SecurityMatrixVersion? SecurityMatrixVersion { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore]
    public OrganizationUnit? OrganizationUnit { get; private set; }

    [JsonIgnore]
    public Position? Position { get; private set; }

    [JsonIgnore]
    public TechnicalAccessResource? TechnicalAccessResource { get; private set; }

    [JsonIgnore]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore]
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
