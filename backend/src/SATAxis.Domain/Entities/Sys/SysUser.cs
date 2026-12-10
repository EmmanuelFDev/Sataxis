using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Usuario interno que inicia sesión y recibe permisos dentro de SATAxis.
/// </summary>
public sealed class SysUser : PublicEntity
{
    public bool CreationPending { get; set; }

    /// <summary>
    /// Nombre asociado a SysUser.
    /// </summary>
    public string Username { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Email.
    /// </summary>
    public string Email { get; set; } = string.Empty;
    /// <summary>
    /// Nombre asociado a Display.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>
    /// Huella de integridad asociada a Password.
    /// </summary>
    [JsonIgnore]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// Valor almacenado en PasswordMetadata.
    /// </summary>
    [JsonIgnore]
    public string PasswordMetadata { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a SysUser.
    /// </summary>
    public string UserType { get; set; } = SysUserTypes.Internal;
    /// <summary>
    /// Valor almacenado en AuthenticationSource.
    /// </summary>
    public string AuthenticationSource { get; set; } = SysAuthenticationSources.Internal;
    /// <summary>
    /// Identificador asociado a ExternalObject.
    /// </summary>
    public string ExternalObjectId { get; set; } = string.Empty;
    /// <summary>
    /// Nombre asociado a ExternalDistinguished.
    /// </summary>
    public string ExternalDistinguishedName { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en ExternalSecurityIdentifier.
    /// </summary>
    public string ExternalSecurityIdentifier { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en AllowLocalPasswordFallback.
    /// </summary>
    public bool AllowLocalPasswordFallback { get; set; }
    /// <summary>
    /// Indica si se cumple la condición Active.
    /// </summary>
    public bool IsActive { get; set; } = true;
    /// <summary>
    /// Fecha y hora del último inicio de sesión registrado.
    /// </summary>
    public DateTimeOffset? LastLoginAt { get; set; }
    /// <summary>
    /// Fecha y hora asociada a LastDirectorySync.
    /// </summary>
    public DateTimeOffset? LastDirectorySyncAt { get; set; }
    /// <summary>
    /// Valor almacenado en MustChangePassword.
    /// </summary>
    public bool MustChangePassword { get; set; }
    /// <summary>
    /// Valor almacenado en FailedLoginAttempts.
    /// </summary>
    public int FailedLoginAttempts { get; set; }
    /// <summary>
    /// Valor almacenado en LockedUntil.
    /// </summary>
    public DateTimeOffset? LockedUntil { get; set; }
    /// <summary>
    /// Identificador opcional de la Persona representada por este Usuario del Sistema.
    /// </summary>
    public long? PersonId { get; set; }

    /// <summary>
    /// Persona representada por este Usuario del Sistema, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }

    /// <summary>
    /// Asignaciones directas de Roles de acceso del Sistema.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysUserRole>? UserRoles { get; private set; }

    /// <summary>
    /// Membresías persistidas en Grupos de acceso del Sistema.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysUserGroup>? UserGroups { get; private set; }
}
