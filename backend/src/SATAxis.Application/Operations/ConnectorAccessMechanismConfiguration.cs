using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

/// <summary>Instancia reutilizable de un mecanismo dentro de la configuración del Conector.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConnectorAccessMechanismConfiguration
{
    public Guid Id { get; init; }
    [Required(ErrorMessage = "El campo {0} es obligatorio."), MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string Name { get; init; } = "";
    [Required(ErrorMessage = "El campo {0} es obligatorio."), MaxLength(64, ErrorMessage = "El campo {0} admite hasta 64 caracteres.")] public string Kind { get; init; } = "";
    public bool Enabled { get; init; } = true;
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string Schema { get; init; } = "dbo";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string Table { get; init; } = "";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string AccountColumn { get; init; } = "";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string AccessColumn { get; init; } = "";
    [RegularExpression("Name|ExternalId", ErrorMessage = "El valor de {0} no está admitido.")] public string AccountKey { get; init; } = "Name";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string ApplicationColumn { get; init; } = "";
    [RegularExpression("Text|Int32|Int64", ErrorMessage = "El tipo del identificador externo no está admitido.")]
    public string ApplicationIdentifierType { get; init; } = "Text";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string StatusColumn { get; init; } = "";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string ActiveValue { get; init; } = "Active";
    [MaxLength(128, ErrorMessage = "El campo {0} admite hasta 128 caracteres.")] public string RevokedValue { get; init; } = "Revoked";
    [MaxLength(512, ErrorMessage = "El campo {0} admite hasta 512 caracteres.")] public string MinimumAccessReference { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(32000)] public string AccessQuery { get; init; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(32000)] public string ScopedAccessQuery { get; init; } = "";
    public IReadOnlyList<ConnectorAccessMechanismOperation> Operations { get; init; } = [];
}
