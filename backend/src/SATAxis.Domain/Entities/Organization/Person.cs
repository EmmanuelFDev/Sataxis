using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Persona central del modelo organizativo; puede existir sin asignación organizativa y no duplica unidad ni posición en sus columnas.
/// </summary>
public sealed class Person : PublicEntity
{
    /// <summary>Reserva inerte del alta; no puede recibir relaciones antes de su aplicación conjunta.</summary>
    [JsonIgnore]
    public bool CreationPending { get; set; }

    /// <summary>Épocas por atributo de nombres: detectan cambios A→B→A sin depender de notas u otros metadatos.</summary>
    [JsonIgnore]
    public string AccountNameInputRevisionsJson { get; set; } = "{}";
    /// <summary>
    /// Número de empleado de la persona asignada.
    /// </summary>
    public string EmployeeNumber { get; set; } = string.Empty;
    /// <summary>
    /// Nombre asociado a First.
    /// </summary>
    public string FirstName { get; set; } = string.Empty;
    /// <summary>
    /// Nombre asociado a Last.
    /// </summary>
    public string LastName { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Email.
    /// </summary>
    public string Email { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en DocumentNumber.
    /// </summary>
    public string? DocumentNumber { get; set; }
    /// <summary>
    /// Tipo de vínculo laboral de la Persona, por ejemplo empleado o contratista.
    /// </summary>
    public string EmploymentType { get; set; } = "Employee";
    /// <summary>
    /// Estado asociado a Employment.
    /// </summary>
    public string EmploymentStatus { get; set; } = "Active";
    /// <summary>
    /// Fecha asociada a Hire.
    /// </summary>
    public DateTimeOffset? HireDate { get; set; }
    /// <summary>
    /// Fecha asociada a Termination.
    /// </summary>
    public DateTimeOffset? TerminationDate { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Company.
    /// </summary>
    public long? CompanyId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a CostCenter.
    /// </summary>
    public long? CostCenterId { get; set; }
    /// <summary>
    /// Notas adicionales asociadas a la entidad.
    /// </summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Nombre completo formado a partir del nombre y el apellido de la persona.
    /// </summary>
    public string FullName => string.Join(' ', new[] { FirstName, LastName }.Where(x => !string.IsNullOrWhiteSpace(x)));

    /// <summary>
    /// Empresa a la que pertenece la persona, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Company? Company { get; private set; }

    /// <summary>
    /// Centro de costo al que pertenece la persona, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CostCenter? CostCenter { get; private set; }



    /// <summary>
    /// Asignaciones de la persona a pares Unidad-Posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonOrganizationalAssignment>? OrganizationalAssignments { get; private set; }

    /// <summary>
    /// Roles laborales adicionales concedidos directamente a la persona.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAdditionalLaborRoleAssignment>? AdditionalLaborRoleAssignments { get; private set; }

    /// <summary>
    /// Asignaciones de roles ágiles de la persona.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAgileRoleAssignment>? AgileRoleAssignments { get; private set; }

    /// <summary>
    /// Cuentas técnicas asociadas a la identidad de la persona mediante Account.PersonId.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<Account>? Accounts { get; private set; }

    /// <summary>
    /// Usuarios internos históricos o vigentes vinculados con la persona.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysUser>? SysUsers { get; private set; }
}
