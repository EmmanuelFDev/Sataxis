import type { EntityId } from '@/shared/entityId';
import {
  systemLocalDateTimeToUtc,
  utcToSystemDateTimeInput,
} from '@/services/systemTimeZone';
import type {
  JsonValue,
  ScheduledJobParameters,
  ScheduleType,
  WeekDay,
} from './scheduledJob.types';

export function todayIsoDate(systemLocalNow: string): string {
  return systemLocalNow.slice(0, 10);
}

export function toLocalParts(
  value: string | null | undefined,
  ianaTimeZone: string,
  systemLocalNow: string,
): { date: string; time: string } {
  if (!value) return { date: todayIsoDate(systemLocalNow), time: '02:00' };
  const local = utcToSystemDateTimeInput(value, ianaTimeZone);
  return local
    ? { date: local.slice(0, 10), time: local.slice(11, 16) }
    : { date: todayIsoDate(systemLocalNow), time: '02:00' };
}

export function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(max, value));
}

export function safeJson(value: string | null | undefined): Record<string, JsonValue> {
  if (!value || typeof value !== 'string') return {};
  try {
    const parsed = JSON.parse(value);
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
      ? (parsed as Record<string, JsonValue>)
      : {};
  } catch {
    return {};
  }
}

export function cronForComparison(value: string): string {
  const fields = value.trim().split(/ +/);
  return fields.length === 5 ? fields.map(field => field.split(',').sort().join(',')).join(' ') : value;
}

export function connectorIdFromParameters(value: string | null | undefined): EntityId | '' {
  const json = safeJson(value);
  const connectorId = json.connectorId;
  return typeof connectorId === 'string' && connectorId.trim().length > 0
    ? (connectorId as EntityId)
    : '';
}

export function mergeParameters(
  value: string | null | undefined,
  metadata: Record<string, JsonValue>,
): Record<string, JsonValue> {
  return { ...safeJson(value), ...metadata };
}

export function buildConnectorReadParameters(
  value: string | null | undefined,
  metadata: Record<string, JsonValue>,
  connectorId: EntityId | '',
): ScheduledJobParameters {
  if (!connectorId) {
    throw new Error('Debes seleccionar un Conector para la sincronización.');
  }
  return {
    ...mergeParameters(value, metadata),
    connectorId,
    dryRun: false,
  };
}

export interface BuildScheduleResult {
  cronExpression: string;
  nextRunAt: string | null;
  metadata: {
    startDate: string;
    startTime: string;
    daysOfWeek: WeekDay[];
    dayOfMonth: number;
    scheduleBuiltBy: string;
  };
}

export function buildSchedulePayload(
  scheduleType: ScheduleType,
  startDate: string,
  startTime: string,
  weekDays: WeekDay[],
  monthDay: string,
  cronExpression: string,
  ianaTimeZone: string,
  systemLocalNow: string,
): BuildScheduleResult {
  const [hour = '0', minute = '0'] = startTime.split(':');
  const day = clamp(Number(monthDay) || 1, 1, 31);
  const days: WeekDay[] = weekDays.length ? [...weekDays].sort() : ['MON'];
  const firstRun =
    scheduleType === 'Manual'
      ? null
      : systemLocalDateTimeToUtc(
          `${startDate || todayIsoDate(systemLocalNow)}T${startTime || '02:00'}`,
          ianaTimeZone,
        );

  const cron =
    scheduleType === 'Daily'
      ? `${Number(minute)} ${Number(hour)} * * *`
      : scheduleType === 'Weekly'
        ? `${Number(minute)} ${Number(hour)} * * ${days.join(',')}`
        : scheduleType === 'Monthly'
          ? `${Number(minute)} ${Number(hour)} ${day} * *`
          : scheduleType === 'Quarterly'
            ? `${Number(minute)} ${Number(hour)} ${day} 1,4,7,10 *`
            : scheduleType === 'Cron'
              ? cronExpression
              : '';

  return {
    cronExpression: cron,
    nextRunAt: firstRun,
    metadata: {
      startDate,
      startTime,
      daysOfWeek: days,
      dayOfMonth: day,
      scheduleBuiltBy: 'ui-friendly-scheduler',
    },
  };
}
