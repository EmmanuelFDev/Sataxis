using SATAxis.Application.Common;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record SaveAgileStructureRequest(
    string Code,
    string Name,
    string? Description,
    string? Objective,
    [param: RegularExpression(AgileModelStatuses.ValidationPattern)] string? Status,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    Guid? TribeId,
    Guid? OwnerPersonId,
    Guid? ProductOwnerPersonId,
    Guid? TechnicalLeadPersonId,
    Guid? FunctionalOwnerPersonId,
    Guid? SponsorOrganizationUnitId,
    string? RowVersion,
    string? Reason
)
{
    [JsonIgnore] public IReadOnlyList<string>? RequestedProperties { get; init; }
    public IReadOnlyList<Guid> BusinessProcessIds { get; init; } = [];
    [JsonIgnore] public long? InternalTribeId { get; init; }
    [JsonIgnore] public long? InternalOwnerPersonId { get; init; }
    [JsonIgnore] public long? InternalProductOwnerPersonId { get; init; }
    [JsonIgnore] public long? InternalTechnicalLeadPersonId { get; init; }
    [JsonIgnore] public long? InternalFunctionalOwnerPersonId { get; init; }
    [JsonIgnore] public long? InternalSponsorOrganizationUnitId { get; init; }
    [JsonIgnore] public IReadOnlyList<long> InternalBusinessProcessIds { get; init; } = [];
}
