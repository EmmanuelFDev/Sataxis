import { useMemo } from 'react';
import { cn } from '@/lib/utils';
import { UiTooltip, type UiTooltipPage } from '@/components/tooltip/tooltip';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import { translateQueueName } from '@/features/worker-operations/workerOperationsUtils';
import { functionalMessage, translateStatusForLog } from '../domain/workerLogPresentation';
import type {
  WorkerLogTimelineBucket,
  WorkerLogTimelineSnapshot,
  WorkerLogTimelineValues,
} from '../domain/workerLog.types';

type WorkerLogChartLevel = keyof WorkerLogTimelineValues;

interface TimelineSeries {
  key: WorkerLogChartLevel;
  label: string;
  colorClassName: string;
}

const MAX_VISIBLE_BUCKETS = 96;
const SERIES: readonly TimelineSeries[] = [
  { key: 'information', label: 'Información', colorClassName: 'bg-blue-500' },
  { key: 'warning', label: 'Advertencia', colorClassName: 'bg-amber-500' },
  { key: 'error', label: 'Error', colorClassName: 'bg-rose-500' },
  { key: 'debug', label: 'Diagnóstico', colorClassName: 'bg-slate-400' },
  { key: 'other', label: 'Otros', colorClassName: 'bg-slate-600' },
];
const SERIES_BY_KEY = new Map<WorkerLogChartLevel, TimelineSeries>(
  SERIES.map(series => [series.key, series]),
);

export function buildTimelineBuckets(
  buckets: readonly WorkerLogTimelineBucket[],
): WorkerLogTimelineBucket[] {
  const active = buckets.filter(bucket => bucket.total > 0);
  if (active.length <= MAX_VISIBLE_BUCKETS) return active;
  return active.slice(-MAX_VISIBLE_BUCKETS);
}

export function bucketTooltipPages(
  bucket: WorkerLogTimelineBucket,
  timeZone: string,
): UiTooltipPage[] {
  const formattedTime = formatUtcInSystemTimeZone(new Date(bucket.timestamp), timeZone);
  const visibleDetails = SERIES.filter(series => bucket.values[series.key] > 0);
  const entries = bucket.entries ?? [];
  const queueLabels = Array.from(
    new Set(
      entries
        .map(entry => (entry.queueName ? translateQueueName(entry.queueName) : ''))
        .filter(Boolean),
    ),
  );

  const summaryPage: UiTooltipPage = {
    eyebrow: formattedTime,
    title: `${bucket.total.toLocaleString('es-AR')} ${bucket.total === 1 ? 'registro' : 'registros'}`,
    subtitle: (
      <div className="space-y-1.5">
        {visibleDetails.map(series => (
          <div key={series.key} className="flex items-center justify-between gap-4">
            <span className="inline-flex items-center gap-1.5 text-secondary-color">
              <span className={cn('size-2 rounded-[2px]', series.colorClassName)} aria-hidden="true" />
              {series.label}
            </span>
            <span className="font-mono font-semibold tabular-nums text-primary-color">
              {bucket.values[series.key].toLocaleString('es-AR')}
            </span>
          </div>
        ))}
      </div>
    ),
    meta: queueLabels.length > 0
      ? queueLabels.join(' · ')
      : undefined,
  };

  const entryPages: UiTooltipPage[] = entries.map(entry => {
    const series = SERIES_BY_KEY.get(entry.level) ?? SERIES[SERIES.length - 1];
    const queueLabel = entry.queueName ? translateQueueName(entry.queueName) : '';
    const statusLabel = entry.status ? translateStatusForLog(entry.status) : '';
    const subtitleParts = [statusLabel, entry.workerName].filter(Boolean);
    const shortId = entry.executionQueueItemId ? entry.executionQueueItemId.slice(0, 8) : '';

    return {
      icon: <span className={cn('size-2.5 rounded-[3px]', series.colorClassName)} aria-hidden="true" />,
      eyebrow: [series.label, queueLabel].filter(Boolean).join(' · '),
      title: functionalMessage(entry.message || 'Evento registrado'),
      subtitle: subtitleParts.length > 0 ? subtitleParts.join(' · ') : undefined,
      meta: [formattedTime, shortId ? `Trabajo ${shortId}` : ''].filter(Boolean).join(' · '),
    };
  });

  return [summaryPage, ...entryPages];
}

function formatAxisTimestamp(timestamp: number, span: number, timeZone: string) {
  const includesDate = span >= 24 * 60 * 60_000;
  const includesSeconds = span < 2 * 60_000;
  return new Intl.DateTimeFormat('es-AR', {
    ...(includesDate ? { day: '2-digit' as const, month: '2-digit' as const } : {}),
    hour: '2-digit',
    minute: '2-digit',
    ...(includesSeconds ? { second: '2-digit' as const } : {}),
    hourCycle: 'h23',
    timeZone,
  }).format(new Date(timestamp));
}

function StackedTimelineChart({
  buckets,
  timeZone,
}: {
  buckets: readonly WorkerLogTimelineBucket[];
  timeZone: string;
}) {
  const maxTotal = Math.max(1, ...buckets.map(bucket => bucket.total));

  return (
    <div
      className="relative mt-2 flex h-24 items-end justify-end gap-1 overflow-hidden px-1 pt-2"
      role="img"
      aria-label="Distribución de los registros recibidos en tiempo real"
    >
      {buckets.map((bucket) => {
        const stackHeight = bucket.total > 0
          ? Math.max(5, (bucket.total / maxTotal) * 100)
          : 0;
        const details = SERIES
          .filter(series => bucket.values[series.key] > 0)
          .map(series => `${series.label}: ${bucket.values[series.key]}`)
          .join(' · ');

        return (
          <UiTooltip
            key={bucket.timestamp}
            disabled={bucket.total === 0}
            delay={100}
            side="top"
            align="center"
            sideOffset={6}
            triggerClassName="group flex h-full w-2 min-w-2 shrink-0 items-end justify-center"
            pages={bucketTooltipPages(bucket, timeZone)}
          >
            <div
              className="flex w-2 flex-col-reverse overflow-hidden rounded-[1px] transition-opacity group-hover:opacity-80"
              aria-label={`${formatUtcInSystemTimeZone(new Date(bucket.timestamp), timeZone)} · ${details}`}
              style={{ height: `${stackHeight}%` }}
            >
              {SERIES.map((series) => {
                const count = bucket.values[series.key];
                if (count === 0 || bucket.total === 0) return null;
                return (
                  <span
                    key={series.key}
                    className={series.colorClassName}
                    style={{ height: `${(count / bucket.total) * 100}%` }}
                    data-series={series.key}
                    data-count={count}
                    aria-hidden="true"
                  />
                );
              })}
            </div>
          </UiTooltip>
        );
      })}
    </div>
  );
}

export function WorkerLogsRealtimeTimelineChart({
  timeline,
}: {
  timeline: WorkerLogTimelineSnapshot;
}) {
  const { data: systemTimeZone } = useSystemTimeZone();
  const timeZone = systemTimeZone?.ianaId ?? 'UTC';
  const buckets = useMemo(
    () => buildTimelineBuckets(timeline.buckets),
    [timeline.buckets],
  );
  const visibleSeries = useMemo(
    () => SERIES.filter(series => buckets.some(bucket => bucket.values[series.key] > 0)),
    [buckets],
  );
  const firstTimestamp = buckets[0]?.timestamp ?? 0;
  const lastTimestamp = buckets.at(-1)?.timestamp ?? firstTimestamp;
  const span = Math.max(0, lastTimestamp - firstTimestamp);

  if (timeline.total === 0) return null;

  return (
    <section
      className="rounded-xl border border-soft bg-transparent px-3 py-2.5"
      aria-label="Actividad de logs en tiempo real"
    >
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
        <div className="flex min-w-0 items-baseline gap-1.5">
          <span className="font-mono text-lg font-semibold tabular-nums text-primary-color">
            {new Intl.NumberFormat('es-AR').format(timeline.total)}
          </span>
          <span className="text-sm font-normal text-secondary-color">
            eventos recibidos · sesión actual
          </span>
        </div>
        <div className="flex flex-wrap items-center justify-end gap-x-4 gap-y-1 text-sm text-secondary-color">
          {visibleSeries.map(series => (
            <span key={series.key} className="inline-flex items-center gap-1.5 whitespace-nowrap">
              <span className={cn('size-2 rounded-[2px]', series.colorClassName)} aria-hidden="true" />
              {series.label}
            </span>
          ))}
        </div>
      </div>

      {buckets.length > 0 ? (
        <>
          <StackedTimelineChart buckets={buckets} timeZone={timeZone} />
          <div className="mt-1 flex justify-end font-mono text-[11px] text-placeholder-color">
            <span>
              {firstTimestamp !== lastTimestamp
                ? `${formatAxisTimestamp(firstTimestamp, span, timeZone)} — ${formatAxisTimestamp(lastTimestamp, span, timeZone)}`
                : formatAxisTimestamp(lastTimestamp, span, timeZone)}
            </span>
          </div>
        </>
      ) : (
        <div className="flex h-24 items-center justify-center text-xs text-secondary-color">
          El gráfico se completará con los eventos recibidos durante esta sesión.
        </div>
      )}
    </section>
  );
}
