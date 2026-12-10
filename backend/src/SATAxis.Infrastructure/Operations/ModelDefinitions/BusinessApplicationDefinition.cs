using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BusinessApplicationProfileDefinition(
    [property: JsonRequired] string Code, [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description, [property: JsonRequired] string? Criticality,
    [property: JsonRequired] Guid? FunctionalOwnerPersonId, [property: JsonRequired] Guid? TechnicalOwnerPersonId,
    [property: JsonRequired] string? Status, [property: JsonRequired] string? CertificationFrequency,
    [property: JsonRequired] IReadOnlyList<Guid>? BusinessProcessIds, [property: JsonRequired] IReadOnlyList<Guid>? ConnectorIds)
{
    public static BusinessApplicationProfileDefinition From(SaveBusinessApplicationRequest value) => new(
        value.Code, value.Name, value.Description, value.Criticality, value.FunctionalOwnerPersonId,
        value.TechnicalOwnerPersonId, value.Status, value.CertificationFrequency, value.BusinessProcessIds, value.ConnectorIds);
    public SaveBusinessApplicationRequest ToRequest() => new(Code, Name, Description, Criticality, FunctionalOwnerPersonId,
        TechnicalOwnerPersonId, Status, CertificationFrequency, BusinessProcessIds, ConnectorIds);
    public PutBusinessApplicationRequest ToUpdateRequest(byte[] version) => new()
    {
        Code = Code, Name = Name, Description = Description!, Criticality = Criticality!, FunctionalOwnerPersonId = FunctionalOwnerPersonId,
        TechnicalOwnerPersonId = TechnicalOwnerPersonId, Status = Status!, CertificationFrequency = CertificationFrequency!,
        BusinessProcessIds = BusinessProcessIds!.ToArray(), RowVersion = version.ToArray()
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BusinessApplicationDefinition(
    [property: JsonRequired] BusinessApplicationProfileDefinition Application,
    [property: JsonRequired] ApplicationPermissionDefinition[] Permissions,
    [property: JsonRequired] ApplicationRoleDefinition[] Roles,
    [property: JsonRequired] ApplicationConnectorDefinition[]? ConnectorConfigurations)
{
    public static BusinessApplicationDefinition From(SaveBusinessApplicationDefinitionRequest value) => new(
        BusinessApplicationProfileDefinition.From(value.Application),
        value.Permissions.Select(change => new ApplicationPermissionDefinition(change.Key, change.Id, change.Operation,
            change.Definition is null ? null : TechnicalPermissionDefinition.From(change.Definition))).ToArray(),
        value.Roles.Select(change => new ApplicationRoleDefinition(change.Key, change.Id, change.Operation,
            change.Definition is null ? null : TechnicalRoleDefinition.From(change.Definition))).ToArray(),
        value.ConnectorConfigurations?.Select(change => new ApplicationConnectorDefinition(change.ConnectorId, change.ExternalApplicationIdentifier)).ToArray());

    public SaveBusinessApplicationDefinitionRequest ToRequest(string? version, ApplicationDefinitionCommandMetadata metadata) => new(
        Application.ToRequest(), version,
        Permissions.Select(change => {
            var command = metadata.Permissions.Single(item => item.Key == change.Key);
            return new ApplicationPermissionDraftChange(change.Key, change.Id, change.Operation,
                change.Definition is null ? null : change.Definition.ToRequest(command.DefinitionVersion) with { Reason = command.Reason }, command.Version);
        }).ToArray(),
        Roles.Select(change => {
            var command = metadata.Roles.Single(item => item.Key == change.Key);
            return new ApplicationRoleDraftChange(change.Key, change.Id, change.Operation,
                change.Definition is null ? null : change.Definition.ToRequest(command.DefinitionVersion) with { Reason = command.Reason }, command.Version);
        }).ToArray(), metadata.Reason, metadata.OriginalConnectorIds,
        ConnectorConfigurations?.Select(change => new ApplicationConnectorConfigurationChange(change.ConnectorId,
            change.ExternalApplicationIdentifier, metadata.Connectors.Single(item => item.Key == change.ConnectorId).Version)).ToArray());
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApplicationPermissionDefinition([property: JsonRequired] Guid Key, [property: JsonRequired] Guid? Id,
    [property: JsonRequired] string Operation, [property: JsonRequired] TechnicalPermissionDefinition? Definition);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApplicationRoleDefinition([property: JsonRequired] Guid Key, [property: JsonRequired] Guid? Id,
    [property: JsonRequired] string Operation, [property: JsonRequired] TechnicalRoleDefinition? Definition);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApplicationConnectorDefinition([property: JsonRequired] Guid ConnectorId,
    [property: JsonRequired] string ExternalApplicationIdentifier);
internal sealed record ApplicationChildCommandMetadata(Guid Key, string? Version, string? DefinitionVersion, string? Reason);
internal sealed record ApplicationDefinitionCommandMetadata(string? Reason, IReadOnlyList<Guid>? OriginalConnectorIds,
    ApplicationChildCommandMetadata[] Permissions, ApplicationChildCommandMetadata[] Roles, ApplicationChildCommandMetadata[] Connectors)
{
    public static ApplicationDefinitionCommandMetadata From(SaveBusinessApplicationDefinitionRequest value) => new(value.Reason, value.OriginalConnectorIds,
        value.Permissions.Select(change => new ApplicationChildCommandMetadata(change.Key, change.RowVersion, change.Definition?.RowVersion, change.Definition?.Reason)).ToArray(),
        value.Roles.Select(change => new ApplicationChildCommandMetadata(change.Key, change.RowVersion, change.Definition?.RowVersion, change.Definition?.Reason)).ToArray(),
        value.ConnectorConfigurations?.Select(change => new ApplicationChildCommandMetadata(change.ConnectorId, change.RowVersion, null, null)).ToArray() ?? []);
}
