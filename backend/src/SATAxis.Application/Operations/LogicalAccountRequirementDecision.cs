using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record LogicalAccountRequirementDecision(
    Guid ApplicationId, Guid ConnectorId, bool IsReturn, string PreviewVersion,
    LogicalAccountDecisionMode Mode, Guid? AssignedUserId = null, ManualLogicalAccountDraft? ManualAccount = null,
    Guid? ExistingAccountId = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ManualLogicalAccountDraft(
    string Username, string? Domain, string? Notes, bool IsPrivileged, bool IsMainAccount, string? Reason);

[JsonConverter(typeof(JsonStringEnumConverter<LogicalAccountDecisionMode>))]
public enum LogicalAccountDecisionMode
{
    Deferred = 1,
    Automatic = 2,
    Manual = 3,
    Reuse = 4
}
