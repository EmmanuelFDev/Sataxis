using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

/// <summary>Cambio del vínculo dentro del guardado transaccional de la Aplicación.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplicationConnectorConfigurationChange(
    Guid ConnectorId,
    [param: Required(AllowEmptyStrings = true), MaxLength(128)] string ExternalApplicationIdentifier,
    string? RowVersion);
