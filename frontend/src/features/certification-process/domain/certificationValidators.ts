import type {
  CertificationFormState,
  CertificationRecurrenceState,
} from './certificationDraftMapper';
import { buildScopeDefinition } from '../certificationProcessModel';
import { validateCertificationScopeSelection } from '../certificationScopeDefinition';
import { systemLocalDateTimeToUtc } from '@/services/systemTimeZone';

export type WizardStepId = 'basic-info' | 'dimensions' | 'scheduling' | 'confirmation';

export interface ValidationResult {
  isValid: boolean;
  errors: Record<string, string>;
  firstError?: string;
  failedStepId?: WizardStepId;
}

const weekDayIndex: Record<CertificationRecurrenceState['weekDay'], number> = {
  Sunday: 0,
  Monday: 1,
  Tuesday: 2,
  Wednesday: 3,
  Thursday: 4,
  Friday: 5,
  Saturday: 6,
};

function localDateParts(value: string) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(value);
  if (!match) return null;
  return { year: Number(match[1]), month: Number(match[2]), day: Number(match[3]) };
}

function dateText(year: number, month: number, day: number) {
  return `${year}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
}

function dateFromUtc(value: Date) {
  return dateText(value.getUTCFullYear(), value.getUTCMonth() + 1, value.getUTCDate());
}

function relativeDay(
  year: number,
  month: number,
  ordinal: CertificationRecurrenceState['weekOrdinal'],
  weekDay: CertificationRecurrenceState['weekDay']
) {
  const targetWeekDay = weekDayIndex[weekDay];
  const daysInMonth = new Date(Date.UTC(year, month, 0)).getUTCDate();
  if (ordinal === 'Last') {
    const lastWeekDay = new Date(Date.UTC(year, month - 1, daysInMonth)).getUTCDay();
    return daysInMonth - ((lastWeekDay - targetWeekDay + 7) % 7);
  }

  const occurrence = {
    First: 1,
    Second: 2,
    Third: 3,
    Fourth: 4,
  }[ordinal];
  const firstWeekDay = new Date(Date.UTC(year, month - 1, 1)).getUTCDay();
  return 1 + ((targetWeekDay - firstWeekDay + 7) % 7) + (occurrence - 1) * 7;
}

function occurrenceInMonth(
  rec: CertificationRecurrenceState,
  year: number,
  month: number
) {
  const daysInMonth = new Date(Date.UTC(year, month, 0)).getUTCDate();
  const day = rec.dayMode === 'Relative'
    ? relativeDay(year, month, rec.weekOrdinal, rec.weekDay)
    : Math.min(rec.dayOfMonth, daysInMonth);
  return dateText(year, month, day);
}

function firstRecurrenceDate(rec: CertificationRecurrenceState): string | null {
  const start = localDateParts(rec.startLocal);
  if (!start) return null;
  const startDate = dateText(start.year, start.month, start.day);

  if (rec.frequency === 'Daily') return startDate;

  if (rec.frequency === 'Weekly') {
    const startWeekDay = new Date(Date.UTC(start.year, start.month - 1, start.day)).getUTCDay();
    const offset = (weekDayIndex[rec.weekDay] - startWeekDay + 7) % 7;
    return dateFromUtc(new Date(Date.UTC(start.year, start.month - 1, start.day + offset)));
  }

  if (rec.frequency === 'Annual') {
    const currentYearOccurrence = occurrenceInMonth(rec, start.year, rec.month);
    return currentYearOccurrence >= startDate
      ? currentYearOccurrence
      : occurrenceInMonth(rec, start.year + 1, rec.month);
  }

  const interval = rec.monthInterval;
  for (let monthOffset = 0; monthOffset < 24; monthOffset += 1) {
    const candidateMonth = new Date(Date.UTC(start.year, start.month - 1 + monthOffset, 1));
    const year = candidateMonth.getUTCFullYear();
    const month = candidateMonth.getUTCMonth() + 1;
    const isCycleMonth = interval === 1 || ((month - rec.month) % interval + interval) % interval === 0;
    if (!isCycleMonth) continue;
    const candidate = occurrenceInMonth(rec, year, month);
    if (candidate >= startDate) return candidate;
  }

  return null;
}

function isPastLocalMinute(value: string, timeZoneIanaId?: string): boolean {
  const start = timeZoneIanaId
    ? new Date(systemLocalDateTimeToUtc(value, timeZoneIanaId))
    : new Date(value);
  const now = new Date();
  now.setSeconds(0, 0);
  return !Number.isNaN(start.getTime()) && start.getTime() < now.getTime();
}

/**
 * Validaciones de dominio puras para el Proceso de Certificación.
 * Desacopladas de React y de estados de red.
 */
export const certificationValidators = {
  /**
   * Valida el Paso 1: Datos Básicos e Identificación.
   */
  validateBasicInfo(state: CertificationFormState): ValidationResult {
    const errors: Record<string, string> = {};

    if (!state.campaignName.trim()) {
      errors.campaignName = 'Ingresá el nombre de la campaña.';
    } else if (state.campaignName.trim().length > 256) {
      errors.campaignName = 'El nombre de la campaña admite hasta 256 caracteres.';
    }

    if (!state.owner) {
      errors.owner = 'Seleccioná una Identidad responsable de la campaña.';
    }

    const isValid = Object.keys(errors).length === 0;
    return {
      isValid,
      errors,
      firstError: Object.values(errors)[0],
      failedStepId: isValid ? undefined : 'basic-info',
    };
  },

  /**
   * Valida el Paso 2: Dimensiones de Alcance y Frontera Técnica.
   */
  validateDimensions(state: CertificationFormState): ValidationResult {
    const errors: Record<string, string> = {};

    const definition = buildScopeDefinition(state);
    const organizationalErrors = validateCertificationScopeSelection(definition.organizationalSelection, 'organizativa');
    const technicalErrors = validateCertificationScopeSelection(definition.technicalSelection, 'técnica');
    if (organizationalErrors.length > 0) errors.organizational = `Población de Identidades: ${organizationalErrors.join(' ')}`;
    if (technicalErrors.length > 0) errors.technical = `Frontera de Sistemas: ${technicalErrors.join(' ')}`;

    const isValid = Object.keys(errors).length === 0;
    return {
      isValid,
      errors,
      firstError: Object.values(errors)[0],
      failedStepId: isValid ? undefined : 'dimensions',
    };
  },

  /**
   * Valida el Paso 3: Programación y Políticas.
   */
  validateScheduling(state: CertificationFormState, timeZoneIanaId?: string): ValidationResult {
    const errors: Record<string, string> = {};

    if (state.executionMode === 'Recurring') {
      const rec = state.recurrence;

      if (!rec.startLocal) {
        errors.recurrenceStartLocal = 'Ingresá la fecha y hora de inicio de la recurrencia.';
      } else {
        const firstDate = firstRecurrenceDate(rec);
        try {
          const startLocal = firstDate ? `${firstDate}T${rec.startLocal.slice(11, 16)}` : rec.startLocal;
          if (isPastLocalMinute(startLocal, timeZoneIanaId)) {
            errors.recurrenceStartLocal =
              'La primera ocurrencia debe corresponder al minuto actual o ser futura.';
          }
        } catch {
          errors.recurrenceStartLocal = 'Ingresá una fecha y hora local válida para la recurrencia.';
        }
      }

      const calendarDay = rec.frequency === 'Monthly' || rec.frequency === 'Annual';
      if (calendarDay && rec.dayMode === 'DayOfMonth' && (rec.dayOfMonth < 1 || rec.dayOfMonth > 31)) {
        errors.recurrenceDayOfMonth = 'El día del mes debe estar entre 1 y 31.';
      }

      if (rec.frequency === 'Monthly' && ![1, 2, 3, 4, 6].includes(rec.monthInterval)) {
        errors.recurrenceMonthInterval = 'Seleccioná un intervalo mensual válido (1, 2, 3, 4 o 6 meses).';
      }

      if (
        (rec.frequency === 'Annual' || (rec.frequency === 'Monthly' && rec.monthInterval > 1)) &&
        (rec.month < 1 || rec.month > 12)
      ) {
        errors.recurrenceMonth = 'Seleccioná un mes válido.';
      }

      if (rec.endLocalDate && rec.startLocal) {
        const startDate = rec.startLocal.slice(0, 10);
        if (rec.endLocalDate < startDate) {
          errors.recurrenceEndLocalDate = 'La fecha final no puede ser anterior a la fecha inicial.';
        } else {
          const firstOccurrence = firstRecurrenceDate(rec);
          if (firstOccurrence && rec.endLocalDate < firstOccurrence) {
            errors.recurrenceEndLocalDate =
              `La fecha final debe incluir la primera ocurrencia programada (${firstOccurrence}).`;
          }
        }
      }

      if (
        rec.maxOccurrences !== undefined &&
        (rec.maxOccurrences < 1 || rec.maxOccurrences > 1200)
      ) {
        errors.recurrenceMaxOccurrences = 'La cantidad máxima de ocurrencias debe estar entre 1 y 1200.';
      }
    } else if (state.executionMode === 'ScheduleOnce') {
      const dateStr = state.recurrence.startLocal;
      if (!dateStr) {
        errors.dueDate = 'Ingresá la fecha y hora de ejecución de la campaña.';
        errors.startLocal = 'Ingresá la fecha y hora de ejecución de la campaña.';
      } else {
        try {
          if (isPastLocalMinute(dateStr, timeZoneIanaId)) {
            errors.dueDate = 'La fecha programada debe corresponder al minuto actual o ser futura.';
            errors.startLocal = 'La fecha programada debe corresponder al minuto actual o ser futura.';
          }
        } catch {
          errors.dueDate = 'Ingresá una fecha y hora local válida.';
          errors.startLocal = 'Ingresá una fecha y hora local válida.';
        }
      }
    } else if (!state.dueDate) {
      errors.dueDate = 'Ingresá la fecha de ejecución de la campaña.';
    }

    const isValid = Object.keys(errors).length === 0;
    return {
      isValid,
      errors,
      firstError: Object.values(errors)[0],
      failedStepId: isValid ? undefined : 'scheduling',
    };
  },

  /**
   * Validación global antes de guardar borrador o ejecutar.
   */
  validateForSave(state: CertificationFormState, timeZoneIanaId?: string): ValidationResult {
    const basicInfo = this.validateBasicInfo(state);
    const dimensions = this.validateDimensions(state);
    const scheduling = this.validateScheduling(state, timeZoneIanaId);

    const allErrors = {
      ...basicInfo.errors,
      ...dimensions.errors,
      ...scheduling.errors,
    };

    const isValid = Object.keys(allErrors).length === 0;
    const firstStep = !basicInfo.isValid
      ? basicInfo.failedStepId
      : !dimensions.isValid
        ? dimensions.failedStepId
        : scheduling.failedStepId;

    return {
      isValid,
      errors: allErrors,
      firstError: Object.values(allErrors)[0],
      failedStepId: firstStep,
    };
  },

  /**
   * Determina si la campaña está lista para generar la vista previa.
   */
  canPreview(state: CertificationFormState): boolean {
    const dimensions = this.validateDimensions(state);
    return dimensions.isValid;
  },
};
