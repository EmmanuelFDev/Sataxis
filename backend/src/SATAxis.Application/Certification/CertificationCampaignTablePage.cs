using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignTableQuery(int Page=1,int PageSize=100,string? Search=null,string? Status=null,
    string? SortBy="name",string? SortDir="asc",Guid[]? ContextIds=null,Guid[]? LaunchingIds=null);

public sealed record CertificationCampaignTablePage(IReadOnlyList<CertificationCampaignTableRow> Items,
    IReadOnlyList<CertificationCampaignTableRow> ContextItems,int Total,int Page,int PageSize);

public sealed record CertificationCampaignTableRow
{
    [JsonPropertyName("id")] public Guid Id {get;init;}
    [JsonPropertyName("rowVersion")] public string RowVersion {get;init;}="";
    [JsonPropertyName("activeRunId")] public Guid? ActiveRunId {get;init;}
    [JsonPropertyName("activeRunProgress")] public CertificationCampaignRunLiveProgress? ActiveRunProgress {get;init;}
    public Guid PublicId {get;init;}
    public string Code {get;init;}="";
    public string Name {get;init;}="";
    public string Status {get;init;}="";
    [JsonPropertyName("executionMode")] public string ExecutionMode {get;init;}="";
    public DateTimeOffset? StartDate {get;init;}
    public DateTimeOffset? EndDate {get;init;}
    [JsonPropertyName("companyId")] public Guid? CompanyId {get;init;}
    [JsonPropertyName("ownerPersonId")] public Guid? OwnerPersonId {get;init;}
    public int VersionNumber {get;init;}
    public string RecurrenceFrequency {get;init;}="";
    public string RecurrenceWeekDay {get;init;}="";
    public string RecurrenceDayMode {get;init;}="";
    public int? RecurrenceDayOfMonth {get;init;}
    public string RecurrenceWeekOrdinal {get;init;}="";
    public int RecurrenceMonthInterval {get;init;}
    public int? RecurrenceMonth {get;init;}
    public DateTime? RecurrenceStartLocal {get;init;}
    public DateTime? RecurrenceEndLocalDate {get;init;}
    public int? RecurrenceMaxOccurrences {get;init;}
    public int RecurrenceRevision {get;init;}
    public int RecurrenceGeneratedOccurrences {get;init;}
    public string RecurrenceStatus {get;init;}="";
    public DateTimeOffset? NextOccurrenceAt {get;init;}
    [JsonPropertyName("nextExecutionAt")] public DateTimeOffset? NextExecutionAt {get;init;}
    [JsonPropertyName("cronExpression")] public string CronExpression {get;init;}="";
    [JsonPropertyName("scheduleDescription")] public string? ScheduleDescription {get;init;}
    [JsonPropertyName("canEdit")] public bool CanEdit {get;init;}
    [JsonPropertyName("editBlockReason")] public string? EditBlockReason {get;init;}
    [JsonPropertyName("deletionPending")] public bool DeletionPending {get;init;}
    [JsonPropertyName("deletionTaskId")] public Guid? DeletionTaskId {get;init;}
    [JsonPropertyName("canDelete")] public bool CanDelete {get;init;}
    [JsonPropertyName("deleteBlockReason")] public string? DeleteBlockReason {get;init;}
    [JsonPropertyName("governedOperations")] public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations {get;init;}=[];
    [JsonPropertyName("pendingOperations")] public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations {get;init;}=[];
}
