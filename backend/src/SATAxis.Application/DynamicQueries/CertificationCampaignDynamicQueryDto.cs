namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationCampaignDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public Guid? CompanyId { get; init; }
    public Guid? OwnerPersonId { get; init; }
    public Guid? SourceCertificationCampaignId { get; init; }
    public Guid CreationRequestId { get; init; }
    public string Schedule { get; init; } = string.Empty;
    public DateTimeOffset? StartDate { get; init; }
    public DateTimeOffset? EndDate { get; init; }
    public string Status { get; init; } = string.Empty;
    public int VersionNumber { get; init; }
    public string EvaluationVersion { get; init; } = string.Empty;
    public string RecurrenceFrequency { get; init; } = string.Empty;
    public int RecurrenceMonthInterval { get; init; }
    public string RecurrenceDayMode { get; init; } = string.Empty;
    public string RecurrenceWeekDay { get; init; } = string.Empty;
    public string RecurrenceWeekOrdinal { get; init; } = string.Empty;
    public int? RecurrenceDayOfMonth { get; init; }
    public int? RecurrenceMonth { get; init; }
    public DateTime? RecurrenceStartLocal { get; init; }
    public DateTime? RecurrenceEndLocalDate { get; init; }
    public int? RecurrenceMaxOccurrences { get; init; }
    public int RecurrenceGeneratedOccurrences { get; init; }
    public int RecurrenceRevision { get; init; }
    public string RecurrenceStatus { get; init; } = string.Empty;
    public DateTimeOffset? NextOccurrenceAt { get; init; }
    public DateTimeOffset? LastExecutedAt { get; init; }
    public string LastExecutionStatus { get; init; } = string.Empty;
    public CompanyDynamicQueryDto? Company { get; init; }
    public PersonDynamicQueryDto? OwnerPerson { get; init; }
    public CertificationCampaignDynamicQueryDto? SourceCampaign { get; init; }
}
