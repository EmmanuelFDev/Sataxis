import type { EnterpriseLookupItem } from '@/features/catalog/EnterpriseLookupPicker';
import {
  utcToSystemDateTimeInput,
  weekDayFromSystemLocal,
} from '@/services/systemTimeZone';
import {
  certificationScopeOrientations,
  type CertificationScopeOrientation,
} from '../certificationScopeDefinition';
import {
  buildScopeDefinition,
  CERTIFICATION_CAMPAIGN_STATUSES,
  type CertificationCampaignPayload,
  type CertificationCampaignStatus,
  type DraftEditResponse,
  type ExecutionMode,
  type OrganizationalDimensionState,
  type RecurrenceDayMode,
  type RecurrenceFrequency,
  type RecurrenceWeekDay,
  type RecurrenceWeekOrdinal,
  type ScopeDefinitionState,
  type TechnicalDimensionState,
} from '../certificationProcessModel';
import { EntityId } from '@/shared/entityId';

export interface CertificationRecurrenceState {
  frequency: RecurrenceFrequency;
  weekDay: RecurrenceWeekDay;
  dayMode: RecurrenceDayMode;
  dayOfMonth: number;
  weekOrdinal: RecurrenceWeekOrdinal;
  monthInterval: number;
  month: number;
  startLocal: string;
  endLocalDate: string;
  maxOccurrences?: number;
}

/**
 * Estado unificado y consolidado del formulario de campaña de certificación.
 * Elimina la necesidad de múltiples useStates fragmentados.
 */
export interface CertificationFormState {
  campaignCode: string;
  campaignName: string;
  description: string;
  status: CertificationCampaignStatus;
  owner: EnterpriseLookupItem | null;
  orientation: CertificationScopeOrientation;
  organizationalAll: boolean;
  organizationalDimensions: OrganizationalDimensionState[];
  technicalAll: boolean;
  technicalDimensions: TechnicalDimensionState[];
  executionMode: ExecutionMode;
  dueDate: string;
  requireFullDecision: boolean;
  recurrence: CertificationRecurrenceState;
  rowVersion?: string;
  editingCampaignId?: EntityId;
  cloneOnly: boolean;
}

export function currentWeekDay(systemLocalNow: string): RecurrenceWeekDay {
  const days = [
    'Sunday',
    'Monday',
    'Tuesday',
    'Wednesday',
    'Thursday',
    'Friday',
    'Saturday',
  ] as const;
  return days[weekDayFromSystemLocal(systemLocalNow)];
}

export function currentDayOfMonth(systemLocalNow: string): number {
  return Number(systemLocalNow.slice(8, 10));
}

export function currentMonth(systemLocalNow: string): number {
  return Number(systemLocalNow.slice(5, 7));
}

function toSystemLocalDateTime(value: string, timeZoneIanaId?: string): string {
  return timeZoneIanaId
    ? utcToSystemDateTimeInput(value, timeZoneIanaId)
    : value.slice(0, 16);
}

function requiredRecurringValue<T>(value: T | '' | null, field: string): T {
  if (value === '' || value === null) {
    throw new Error(`El backend devolvió una recurrencia sin ${field}.`);
  }
  return value;
}

/**
 * Genera el estado inicial limpio para una nueva campaña.
 */
export function getInitialFormState(timeZoneIanaId?: string): CertificationFormState {
  const now = new Date();
  const currentLocal = timeZoneIanaId
    ? utcToSystemDateTimeInput(now, timeZoneIanaId)
    : now.toISOString().slice(0, 16);

  const randomSuffix = Math.floor(1000 + Math.random() * 9000);

  return {
    campaignCode: `CAMP-${randomSuffix}`,
    campaignName: '',
    description: '',
    status: CERTIFICATION_CAMPAIGN_STATUSES.Draft,
    owner: null,
    orientation: certificationScopeOrientations.organizationalToTechnical,
    organizationalAll: false,
    organizationalDimensions: [],
    technicalAll: false,
    technicalDimensions: [],
    executionMode: 'RunNow',
    dueDate: currentLocal.slice(0, 10),
    requireFullDecision: true,
    recurrence: {
      frequency: 'Monthly',
      weekDay: currentWeekDay(currentLocal),
      dayMode: 'DayOfMonth',
      dayOfMonth: currentDayOfMonth(currentLocal),
      weekOrdinal: 'First',
      monthInterval: 1,
      month: currentMonth(currentLocal),
      startLocal: currentLocal,
      endLocalDate: '',
      maxOccurrences: undefined,
    },
    cloneOnly: false,
  };
}

function hydrateRecurrence(
  campaign: DraftEditResponse['campaign'],
  defaultState: CertificationFormState
): CertificationRecurrenceState {
  if (campaign.executionMode !== 'Recurring') {
    return defaultState.recurrence;
  }

  const frequency = requiredRecurringValue(campaign.recurrenceFrequency, 'frecuencia');
  const startLocal = requiredRecurringValue(
    campaign.recurrenceStartLocal,
    'fecha local inicial'
  ).slice(0, 16);
  const endLocalDate =
    campaign.recurrenceEndLocalDate === null
      ? ''
      : campaign.recurrenceEndLocalDate.slice(0, 10);
  const maxOccurrences =
    campaign.recurrenceMaxOccurrences === null
      ? undefined
      : campaign.recurrenceMaxOccurrences;

  switch (frequency) {
    case 'Daily':
      return {
        frequency: 'Daily',
        weekDay: defaultState.recurrence.weekDay,
        dayMode: 'DayOfMonth',
        dayOfMonth: 1,
        weekOrdinal: 'First',
        monthInterval: 1,
        month: 1,
        startLocal,
        endLocalDate,
        maxOccurrences,
      };

    case 'Weekly': {
      const weekDay = requiredRecurringValue(campaign.recurrenceWeekDay, 'día de la semana');
      return {
        frequency: 'Weekly',
        weekDay,
        dayMode: 'DayOfMonth',
        dayOfMonth: 1,
        weekOrdinal: 'First',
        monthInterval: 1,
        month: 1,
        startLocal,
        endLocalDate,
        maxOccurrences,
      };
    }

    case 'Monthly': {
      const dayMode = requiredRecurringValue(campaign.recurrenceDayMode, 'modo de día');
      const monthInterval = campaign.recurrenceMonthInterval || 1;
      if (dayMode === 'DayOfMonth') {
        const dayOfMonth = requiredRecurringValue(campaign.recurrenceDayOfMonth, 'día del mes');
        return {
          frequency: 'Monthly',
          weekDay: defaultState.recurrence.weekDay,
          dayMode: 'DayOfMonth',
          dayOfMonth,
          weekOrdinal: 'First',
          monthInterval,
          month: 1,
          startLocal,
          endLocalDate,
          maxOccurrences,
        };
      }

      const weekOrdinal = requiredRecurringValue(
        campaign.recurrenceWeekOrdinal,
        'ordinal semanal'
      );
      const weekDay = requiredRecurringValue(campaign.recurrenceWeekDay, 'día de la semana');
      return {
        frequency: 'Monthly',
        weekDay,
        dayMode: 'Relative',
        dayOfMonth: 1,
        weekOrdinal,
        monthInterval,
        month: 1,
        startLocal,
        endLocalDate,
        maxOccurrences,
      };
    }

    case 'Annual': {
      const month = requiredRecurringValue(campaign.recurrenceMonth, 'mes');
      const dayMode = requiredRecurringValue(campaign.recurrenceDayMode, 'modo de día');
      if (dayMode === 'DayOfMonth') {
        const dayOfMonth = requiredRecurringValue(campaign.recurrenceDayOfMonth, 'día del mes');
        return {
          frequency: 'Annual',
          weekDay: defaultState.recurrence.weekDay,
          dayMode: 'DayOfMonth',
          dayOfMonth,
          weekOrdinal: 'First',
          monthInterval: 1,
          month,
          startLocal,
          endLocalDate,
          maxOccurrences,
        };
      }

      const weekOrdinal = requiredRecurringValue(
        campaign.recurrenceWeekOrdinal,
        'ordinal semanal'
      );
      const weekDay = requiredRecurringValue(campaign.recurrenceWeekDay, 'día de la semana');
      return {
        frequency: 'Annual',
        weekDay,
        dayMode: 'Relative',
        dayOfMonth: 1,
        weekOrdinal,
        monthInterval: 1,
        month,
        startLocal,
        endLocalDate,
        maxOccurrences,
      };
    }

    default:
      throw new Error(`Frecuencia de recurrencia desconocida: ${String(frequency)}`);
  }
}

/**
 * Función pura de hidratación: Transforma la respuesta del endpoint de edición/clonación
 * a un objeto CertificationFormState determinístico.
 */
export function draftToFormState(
  result: DraftEditResponse,
  timeZoneIanaId?: string
): CertificationFormState {
  const now = new Date();
  const currentLocal = timeZoneIanaId
    ? utcToSystemDateTimeInput(now, timeZoneIanaId)
    : now.toISOString().slice(0, 16);

  const draftScope = result.scopeDefinition;
  const defaultState = getInitialFormState(timeZoneIanaId);
  const loadedStartAt =
    result.campaign.executionMode === 'ScheduleOnce'
      ? toSystemLocalDateTime(
        requiredRecurringValue(result.campaign.startAt, 'fecha de inicio'),
        timeZoneIanaId
      )
      : currentLocal;
  const recurrence = result.campaign.executionMode === 'ScheduleOnce'
    ? { ...defaultState.recurrence, startLocal: loadedStartAt }
    : hydrateRecurrence(result.campaign, defaultState);

  return {
    editingCampaignId: result.campaign.id,
    cloneOnly: result.cloneOnly,
    rowVersion: result.campaign.rowVersion,
    campaignCode: result.cloneOnly
      ? `CAMP-${Math.floor(1000 + Math.random() * 9000)}`
      : result.campaign.code,
    campaignName: result.cloneOnly
      ? `${result.campaign.name} (Copia)`
      : result.campaign.name,
    description: result.campaign.description,
    status: result.cloneOnly ? CERTIFICATION_CAMPAIGN_STATUSES.Draft : result.campaign.status,
    owner: result.campaign.owner,
    orientation: draftScope.orientation,
    organizationalAll: draftScope.organizationalSelection.all,
    organizationalDimensions: draftScope.organizationalSelection.dimensions.map((dimension) => ({
      key: crypto.randomUUID(),
      type: dimension.type,
      includedItems: dimension.includedItems,
      excludedItems: dimension.excludedItems,
      includeDescendants: dimension.includeDescendants,
    })),
    technicalAll: draftScope.technicalSelection.all,
    technicalDimensions: draftScope.technicalSelection.dimensions.map((dimension) => ({
      key: crypto.randomUUID(),
      type: dimension.type,
      includedItems: dimension.includedItems,
      excludedItems: dimension.excludedItems,
    })),
    executionMode: result.campaign.executionMode,
    dueDate: recurrence.startLocal.slice(0, 10),
    requireFullDecision: true,
    recurrence,
  };
}

/**
 * Serializa el estado consolidado al payload requerido por el backend (draft, clone, run, schedule, preview).
 */
export function formStateToPayload(
  state: CertificationFormState,
  requestId: string = crypto.randomUUID()
): CertificationCampaignPayload {
  const scopeState: ScopeDefinitionState = {
    orientation: state.orientation,
    organizationalAll: state.organizationalAll,
    organizationalDimensions: state.organizationalDimensions,
    technicalAll: state.technicalAll,
    technicalDimensions: state.technicalDimensions,
  };

  const recurring = state.executionMode === 'Recurring';
  const calendarDay =
    state.recurrence.frequency === 'Monthly' || state.recurrence.frequency === 'Annual';
  const relativeDay = calendarDay && state.recurrence.dayMode === 'Relative';

  const description = state.description.trim();

  return {
    requestId,
    scopeDefinition: buildScopeDefinition(scopeState),
    campaignName: state.campaignName.trim(),
    description: description.length === 0 ? undefined : description,
    ownerPersonId: state.owner?.id,
    executionMode: state.executionMode,
    startAt: state.executionMode === 'ScheduleOnce' ? state.recurrence.startLocal : undefined,
    scheduleType:
      state.executionMode === 'ScheduleOnce'
        ? 'Once'
        : state.executionMode === 'Recurring'
          ? 'Recurring'
          : undefined,
    recurrenceFrequency: recurring ? state.recurrence.frequency : undefined,
    recurrenceWeekDay:
      recurring && (state.recurrence.frequency === 'Weekly' || relativeDay)
        ? state.recurrence.weekDay
        : undefined,
    recurrenceDayMode: recurring && calendarDay ? state.recurrence.dayMode : undefined,
    recurrenceDayOfMonth:
      recurring && calendarDay && !relativeDay ? state.recurrence.dayOfMonth : undefined,
    recurrenceWeekOrdinal: recurring && relativeDay ? state.recurrence.weekOrdinal : undefined,
    recurrenceMonthInterval:
      recurring && state.recurrence.frequency === 'Monthly'
        ? state.recurrence.monthInterval
        : undefined,
    recurrenceMonth:
      recurring &&
        (state.recurrence.frequency === 'Annual' ||
          (state.recurrence.frequency === 'Monthly' && state.recurrence.monthInterval > 1))
        ? state.recurrence.month
        : undefined,
    recurrenceStartLocal: recurring ? state.recurrence.startLocal : undefined,
    recurrenceEndLocalDate:
      recurring && state.recurrence.endLocalDate ? state.recurrence.endLocalDate : undefined,
    recurrenceMaxOccurrences: recurring ? state.recurrence.maxOccurrences : undefined,
    remediationMode: 'None',
    rowVersion: state.rowVersion,
  };
}

/**
 * Genera una firma determinística del borrador para detectar cambios sin guardar.
 */
export function serializeDraftSignature(state: CertificationFormState): string {
  return JSON.stringify(formStateToPayload(state, 'static-request-id'));
}
