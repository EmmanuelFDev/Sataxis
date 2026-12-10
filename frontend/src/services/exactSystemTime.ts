/** Un instante siempre lleva zona explícita; una fecha civil no es un instante. */
export function isExactInstant(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/.test(value)
    || !Number.isFinite(Date.parse(value))) return false;
  const civil = value.slice(0, 19);
  const date = new Date(`${civil}Z`);
  return Number.isFinite(date.getTime()) && date.toISOString().slice(0, 19) === civil;
}

export function exactSystemLocal(value: string | Date, zone: string): string {
  const date = value instanceof Date ? value : new Date(value);
  if (!Number.isFinite(date.getTime())) return '';
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
  }).formatToParts(date);
  const part = (key: Intl.DateTimeFormatPartTypes) => parts.find(x => x.type === key)?.value;
  return `${part('year')}-${part('month')}-${part('day')}T${part('hour')}:${part('minute')}:${part('second')}`;
}

/** Devuelve cero candidatos para una hora inexistente y dos cuando se repite por cambio de horario. */
export function exactSystemCandidates(local: string, zone: string): string[] {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2})?$/.test(local)) return [];
  const normalized = local.length === 16 ? `${local}:00` : local;
  const target = Date.parse(`${normalized}Z`);
  if (!Number.isFinite(target) || new Date(target).toISOString().slice(0, 19) !== normalized) return [];
  const candidates = new Set<number>();
  for (const hours of [-48, -24, 0, 24, 48]) {
    const probe = target + hours * 3_600_000;
    const offset = Date.parse(`${exactSystemLocal(new Date(probe), zone)}Z`) - probe;
    candidates.add(target - offset);
  }
  return [...candidates].filter(x => exactSystemLocal(new Date(x), zone) === normalized)
    .sort((a, b) => a - b).map(x => new Date(x).toISOString());
}

export function exactOffsetLabel(instant: string, zone: string): string {
  const offset = (Date.parse(`${exactSystemLocal(instant, zone)}Z`) - Date.parse(instant)) / 60_000;
  const minutes = Math.abs(Math.round(offset));
  return `UTC${offset < 0 ? '-' : '+'}${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`;
}
