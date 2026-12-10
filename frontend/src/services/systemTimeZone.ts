import { useQuery } from '@tanstack/react-query';
import { api } from './api';

export type SystemTimeZoneDescriptor = {
  id: string;
  displayName: string;
  ianaId: string;
  currentUtcOffset: string;
  utcNow: string;
  localNow: string;
};

export const systemTimeZoneQueryKey = ['system-time-zone'] as const;

export function useSystemTimeZone(enabled = true) {
  return useQuery({
    queryKey: systemTimeZoneQueryKey,
    queryFn: ({ signal }) => api.raw<SystemTimeZoneDescriptor>('/api/systemTimeZone', { signal: signal }),
    enabled,
    staleTime: 5 * 60_000,
    refetchOnWindowFocus: false,
  });
}

export const SYSTEM_DATE_FORMAT_OPTIONS: Intl.DateTimeFormatOptions = {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
};

export const SYSTEM_DATE_TIME_FORMAT_OPTIONS: Intl.DateTimeFormatOptions = {
  ...SYSTEM_DATE_FORMAT_OPTIONS,
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
};

export function formatUtcInSystemTimeZone(value: string | Date, ianaId: string, options?: Intl.DateTimeFormatOptions) {
  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) return typeof value === 'string' ? value : '';
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return new Intl.DateTimeFormat('es-AR', {
      ...SYSTEM_DATE_FORMAT_OPTIONS,
      timeZone: 'UTC',
    }).format(date);
  }
  return new Intl.DateTimeFormat('es-AR', {
    ...(options ?? SYSTEM_DATE_TIME_FORMAT_OPTIONS),
    hour12: false,
    hourCycle: 'h23',
    timeZone: ianaId,
  }).format(date);
}

export function utcToSystemDateTimeInput(value: string | Date, ianaId: string) {
  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: ianaId,
    year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  }).formatToParts(date);
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find((item) => item.type === type)?.value ?? '';
  return `${part('year')}-${part('month')}-${part('day')}T${part('hour')}:${part('minute')}`;
}

export function systemLocalDateTimeToUtc(value: string, ianaId: string) {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/.exec(value);
  if (!match) throw new Error('La fecha y hora local no tiene un formato válido.');
  let target = Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3]), Number(match[4]), Number(match[5]));
  for (let adjustment = 0; adjustment <= 180; adjustment += 1) {
    const expected = utcParts(target);
    const candidates = new Set<number>();
    for (const probeHours of [-48, -24, 0, 24, 48]) {
      const probe = target + probeHours * 60 * 60 * 1000;
      const displayed = systemParts(probe, ianaId);
      candidates.add(target - (Date.UTC(displayed.year, displayed.month - 1, displayed.day, displayed.hour, displayed.minute) - probe));
    }
    const matches = Array.from(candidates)
      .filter((candidate) => sameParts(systemParts(candidate, ianaId), expected))
      .sort((left, right) => left - right);
    if (matches.length > 0) return new Date(matches[0]).toISOString();
    target += 60_000;
  }
  throw new Error('La fecha y hora no puede resolverse con la zona horaria general.');
}

function systemParts(epochMilliseconds: number, ianaId: string) {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: ianaId,
    year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  }).formatToParts(new Date(epochMilliseconds));
  const part = (type: Intl.DateTimeFormatPartTypes) => Number(parts.find((item) => item.type === type)?.value ?? 0);
  return { year: part('year'), month: part('month'), day: part('day'), hour: part('hour'), minute: part('minute') };
}

function utcParts(epochMilliseconds: number) {
  const value = new Date(epochMilliseconds);
  return { year: value.getUTCFullYear(), month: value.getUTCMonth() + 1, day: value.getUTCDate(), hour: value.getUTCHours(), minute: value.getUTCMinutes() };
}

function sameParts(left: ReturnType<typeof utcParts>, right: ReturnType<typeof utcParts>) {
  return left.year === right.year && left.month === right.month && left.day === right.day && left.hour === right.hour && left.minute === right.minute;
}

export function addDaysToSystemDate(localDateTime: string, days: number) {
  const [year, month, day] = localDateTime.slice(0, 10).split('-').map(Number);
  if (!year || !month || !day) return '';
  const value = new Date(Date.UTC(year, month - 1, day + days));
  return value.toISOString().slice(0, 10);
}

export function weekDayFromSystemLocal(localDateTime: string) {
  const [year, month, day] = localDateTime.slice(0, 10).split('-').map(Number);
  if (!year || !month || !day) return 0;
  return new Date(Date.UTC(year, month - 1, day)).getUTCDay();
}

export function systemTimeZoneLabel(value: SystemTimeZoneDescriptor) {
  const offset = `UTC${value.currentUtcOffset}`;
  return value.displayName.includes(`(${offset})`)
    ? value.displayName
    : `${value.displayName} (${offset})`;
}
