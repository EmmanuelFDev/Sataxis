export interface CertificationScheduleSettings {
  startAt?: string | null;
  recurrenceFrequency?: string | null;
  recurrenceWeekDay?: string | null;
  recurrenceDayMode?: string | null;
  recurrenceDayOfMonth?: number | null;
  recurrenceWeekOrdinal?: string | null;
  recurrenceMonthInterval?: number | null;
  recurrenceMonth?: number | null;
  recurrenceStartLocal?: string | null;
  recurrenceEndLocalDate?: string | null;
  recurrenceMaxOccurrences?: number | null;
  rowVersion?: string;
  reason?: string;
}

// Sólo la configuración de agenda de Campaña; nunca datos del borrador ni de ejecución.
export function projectCertificationSchedule(value: CertificationScheduleSettings) {
  return {
    startAt: value.startAt ?? null,
    recurrenceFrequency: value.recurrenceFrequency ?? null,
    recurrenceWeekDay: value.recurrenceWeekDay ?? null,
    recurrenceDayMode: value.recurrenceDayMode ?? null,
    recurrenceDayOfMonth: value.recurrenceDayOfMonth ?? null,
    recurrenceWeekOrdinal: value.recurrenceWeekOrdinal ?? null,
    recurrenceMonthInterval: value.recurrenceMonthInterval ?? null,
    recurrenceMonth: value.recurrenceMonth ?? null,
    recurrenceStartLocal: value.recurrenceStartLocal ?? null,
    recurrenceEndLocalDate: value.recurrenceEndLocalDate ?? null,
    recurrenceMaxOccurrences: value.recurrenceMaxOccurrences ?? null,
    rowVersion: value.rowVersion ?? '',
    reason: value.reason ?? '',
  };
}
