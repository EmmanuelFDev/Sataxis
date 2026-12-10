import type { FC } from 'react';
import { cn } from '@/lib/utils';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import { useCurrentTime } from '@/shared/hooks/useCurrentTime';

export interface RelativeDateTimeProps {
  value?: string | Date | null;
  fallback?: string;
  className?: string;
  timeZoneIanaId?: string;
  compact?: boolean;
}

const formatter = new Intl.RelativeTimeFormat('es-AR', { numeric: 'auto' });

export function formatRelativeDateTime(value: string | Date, now = Date.now(), compact = false): string {
  const date = value instanceof Date ? value : new Date(value);
  const timestamp = date.getTime();
  if (Number.isNaN(timestamp)) return '';

  const difference = timestamp - now;
  const absoluteDifference = Math.abs(difference);
  if (absoluteDifference < 60_000) return 'ahora';

  const units: Array<{ unit: Intl.RelativeTimeFormatUnit; milliseconds: number; limit: number }> = [
    { unit: 'minute', milliseconds: 60_000, limit: 60 },
    { unit: 'hour', milliseconds: 3_600_000, limit: 24 },
    { unit: 'day', milliseconds: 86_400_000, limit: 7 },
    { unit: 'week', milliseconds: 604_800_000, limit: 5 },
    { unit: 'month', milliseconds: 2_629_746_000, limit: 12 },
    { unit: 'year', milliseconds: 31_556_952_000, limit: Number.POSITIVE_INFINITY },
  ];

  const selected = units.find(({ milliseconds, limit }) => absoluteDifference < milliseconds * limit) ?? units.at(-1)!;
  const amount = Math.round(difference / selected.milliseconds);
  if (compact && selected.unit === 'minute') {
    return amount < 0 ? `hace ${Math.abs(amount)} min.` : `en ${amount} min.`;
  }
  return formatter.format(amount, selected.unit);
}

export const RelativeDateTime: FC<RelativeDateTimeProps> = ({
  value,
  fallback = '',
  className,
  timeZoneIanaId,
  compact = false,
}) => {
  const now = useCurrentTime({ intervalMs: 60_000 });
  const { data: timeZone } = useSystemTimeZone();
  const ianaId = timeZoneIanaId ?? timeZone?.ianaId ?? 'UTC';

  if (!value) return <span className={cn('text-secondary-color', className)}>{fallback}</span>;

  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) return <span className={cn('text-secondary-color', className)}>{fallback}</span>;

  const exactDateTime = formatUtcInSystemTimeZone(date, ianaId);
  const relativeDateTime = formatRelativeDateTime(date, now, compact);

  return (
    <time
      dateTime={date.toISOString()}
      title={exactDateTime}
      aria-label={`${relativeDateTime}. ${exactDateTime}`}
      className={cn('whitespace-nowrap text-xs font-normal text-secondary-color', className)}
    >
      {relativeDateTime}
    </time>
  );
};

export default RelativeDateTime;
