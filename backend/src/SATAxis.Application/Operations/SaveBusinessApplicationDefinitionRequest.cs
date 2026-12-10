using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBusinessApplicationDefinitionRequest(
    SaveBusinessApplicationRequest Application,
    string? RowVersion,
    IReadOnlyList<ApplicationPermissionDraftChange> Permissions,
    IReadOnlyList<ApplicationRoleDraftChange> Roles,
    [param: System.ComponentModel.DataAnnotations.MaxLength(4000)] string? Reason,
    IReadOnlyList<Guid>? OriginalConnectorIds = null,
    IReadOnlyList<ApplicationConnectorConfigurationChange>? ConnectorConfigurations = null)
{
    [JsonIgnore] public IReadOnlyList<string>? RequestedProperties { get; init; }
}
