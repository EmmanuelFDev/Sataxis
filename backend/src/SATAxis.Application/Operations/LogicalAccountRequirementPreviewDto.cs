using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record LogicalAccountRequirementPreviewDto(
    Guid ApplicationId,
    string ApplicationName,
    Guid ConnectorId,
    string ConnectorName,
    DateTimeOffset EffectiveAt,
    bool IsReturn,
    LogicalAccountRequirementStatus Status,
    string? ProposedName,
    string? NameIssue,
    string PreviewVersion,
    [property: JsonIgnore] string? NamePolicyRevision,
    LogicalAccountRequirementUserDto? SuggestedAssignee = null,
    Guid? ReusableAccountId = null,
    string? TechnicalPlatformName = null,
    [property: JsonIgnore] Guid? ReusableIdentityRevision = null,
    Guid? TechnicalConnectionId = null,
    string? TechnicalConnectionName = null,
    IReadOnlyList<LogicalAccountCandidateDto>? Candidates = null,
    bool AutomaticExistingLink = false);

public sealed record LogicalAccountCandidateDto(Guid AccountId, string Username, string? Domain,
    bool CanLinkAutomatically, [property: JsonIgnore] Guid IdentityRevision,
    [property: JsonIgnore] byte[] RowVersion);

public sealed record LogicalAccountRequirementUserDto(Guid Id, string Label);

[JsonConverter(typeof(JsonStringEnumConverter<LogicalAccountRequirementStatus>))]
public enum LogicalAccountRequirementStatus
{
    MissingAccount,
    UnlinkedAccount,
    AmbiguousAccount,
    UnavailableRecipient,
    UnavailableDestination,
    ReusableAccount
}
