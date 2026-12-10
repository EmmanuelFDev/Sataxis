using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignSummary(
    Guid Id,
    string Code,
    string Name,
    string Type,
    string ScopeName,
    string ScopeType,
    string Status,
    DateTimeOffset? LastRunAt,
    string LastRunStatus,
    int TotalItems,
    int CompliantCount,
    int MissingCount,
    int ExcessCount,
    int OrphanCount,
    int ForbiddenCount,
    int RemediationCount,
    string EvaluationVersion,
    DateTimeOffset? StartDate,
    string RowVersion,
    bool CanManage = false,
    string ManageBlockReason = "",
    bool CanEdit = false,
    string EditBlockReason = "",
    Guid? CurrentResultRunId = null,
    string CurrentResultRunNumber = "",
    DateTimeOffset? CurrentResultStartedAt = null,
    int CurrentDeviationCount = 0,
    int LastRunDeviationCount = 0,
    string RecurrenceFrequency = "",
    string RecurrenceWeekDay = "",
    string RecurrenceDayMode = "",
    int? RecurrenceDayOfMonth = null,
    string RecurrenceWeekOrdinal = "",
    int RecurrenceMonthInterval = 1,
    int? RecurrenceMonth = null,
    string RecurrenceStatus = "",
    DateTime? RecurrenceStartLocal = null,
    DateTime? RecurrenceEndLocalDate = null,
    int? RecurrenceMaxOccurrences = null,
    int RecurrenceRevision = 0,
    int RecurrenceGeneratedOccurrences = 0,
    DateTimeOffset? NextOccurrenceAt = null,
    string CronExpression = "",
    string ScheduleDescription = "",
    string ConfiguredStartAt = "",
    bool DeletionPending = false,
    Guid? DeletionTaskId = null,
    bool CanDelete = false,
    string DeleteBlockReason = "",
    DateTimeOffset? EndDate = null
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
