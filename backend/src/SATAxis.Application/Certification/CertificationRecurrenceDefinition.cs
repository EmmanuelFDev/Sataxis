using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public sealed record CertificationRecurrenceDefinition(
    string Frequency,
    DateTime StartLocal,
    DayOfWeek? WeekDay,
    string? DayMode,
    int? DayOfMonth,
    string? WeekOrdinal,
    int MonthInterval,
    int? Month,
    DateTime? EndLocalDate,
    int? MaxOccurrences
);
