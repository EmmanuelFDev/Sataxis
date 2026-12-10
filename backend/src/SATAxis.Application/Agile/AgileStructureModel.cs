using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileStructureModel(
    Guid Id,
    string Kind,
    string Code,
    string Name,
    string Description,
    string Objective,
    string Status,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    Guid? TribeId,
    string TribeName,
    Guid? OwnerPersonId,
    string OwnerPersonDisplayName,
    Guid? ProductOwnerPersonId,
    string ProductOwnerDisplayName,
    Guid? TechnicalLeadPersonId,
    string TechnicalLeadDisplayName,
    Guid? FunctionalOwnerPersonId,
    string FunctionalOwnerDisplayName,
    Guid? SponsorOrganizationUnitId,
    string SponsorOrganizationUnitName,
    int MemberCount,
    int StructureRoleConfigurationCount,
    int PendingChangeCount,
    string RowVersion,
    [property: JsonIgnore] long InternalId,
    [property: JsonIgnore] long? InternalTribeId,
    [property: JsonIgnore] long? InternalOwnerPersonId,
    [property: JsonIgnore] long? InternalProductOwnerPersonId,
    [property: JsonIgnore] long? InternalTechnicalLeadPersonId,
    [property: JsonIgnore] long? InternalFunctionalOwnerPersonId,
    [property: JsonIgnore] long? InternalSponsorOrganizationUnitId
)
{
    public IReadOnlyList<Guid> BusinessProcessIds { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    [JsonIgnore] public IReadOnlyList<long> InternalBusinessProcessIds { get; init; } = [];
}
