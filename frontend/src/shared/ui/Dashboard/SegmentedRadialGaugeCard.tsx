import { cn } from '@/lib/utils';
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip';
import { useState, type ReactNode } from 'react';

export interface SegmentedRadialGaugeItem {
  id: string;
  label: string;
  value: number;
  color: string;
}

export interface SegmentedRadialGaugeCardProps {
  title: string;
  description?: string;
  total: number;
  scoreLabel: string;
  statusText: string;
  segments: SegmentedRadialGaugeItem[];
  headerRight?: ReactNode;
  className?: string;
}

const ARC_STROKE_WIDTH = 12;
const SEGMENT_STROKE_WIDTH = 8;
const ARC_LENGTH = Math.PI * 82;
const SEGMENT_VISUAL_GAP_PX = 3;
const SEGMENT_PATH_GAP = ((SEGMENT_STROKE_WIDTH + SEGMENT_VISUAL_GAP_PX) / ARC_LENGTH) * 100;

function pointOnArc(progress: number) {
  const angle = Math.PI * (1 - progress / 100);
  return {
    x: 90 + 82 * Math.cos(angle),
    y: 92 - 82 * Math.sin(angle),
  };
}

function createArcSegmentPath(start: number, length: number) {
  const end = Math.min(100, start + length);
  const startPoint = pointOnArc(start);
  const endPoint = pointOnArc(end);
  const largeArcFlag = length > 50 ? 1 : 0;

  return [
    `M ${startPoint.x} ${startPoint.y}`,
    `A 82 82 0 ${largeArcFlag} 1 ${endPoint.x} ${endPoint.y}`,
  ].join(' ');
}

/** Presentación agnóstica de una distribución sobre un semicírculo. */
export function SegmentedRadialGaugeCard({
  title,
  description,
  total,
  scoreLabel,
  statusText,
  segments,
  headerRight,
  className,
}: SegmentedRadialGaugeCardProps) {
  const [hoveredSegmentId, setHoveredSegmentId] = useState<string | null>(null);
  const safeTotal = Math.max(0, total);
  let accumulated = 0;
  const drawableSegments = segments.map((segment, index) => {
    const value = Math.max(0, segment.value);
    const rawStart = safeTotal > 0 ? (accumulated / safeTotal) * 100 : 0;
    const rawLength = safeTotal > 0 ? (value / safeTotal) * 100 : 0;
    accumulated += value;

    const startInset = index === 0 ? 0 : SEGMENT_PATH_GAP / 2;
    const endInset = index === segments.length - 1 ? 0 : SEGMENT_PATH_GAP / 2;
    return {
      ...segment,
      start: rawStart + startInset,
      length: Math.max(0, rawLength - startInset - endInset),
    };
  }).filter((segment) => segment.length > 0);

  return (
    <section className={cn('flex flex-col select-none', className)}>
      <header className="flex items-start justify-between gap-3 pb-2 mb-3 border-b border-zinc-200/80 dark:border-zinc-800">
        <div className="min-w-0">
          <h3 className="m-0 text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100">
            {title}
          </h3>
          {description && (
            <p className="m-0 mt-0.5 text-[11px] text-zinc-500 dark:text-zinc-400">
              {description}
            </p>
          )}
        </div>
        {headerRight}
      </header>

      <div className="relative flex h-[112px] items-end justify-center pt-2">
        <svg
          viewBox="0 0 180 100"
          className="absolute bottom-0 h-[100px] w-[180px] overflow-visible"
          role="img"
          aria-label={`${scoreLabel} ${statusText}`}
        >
          <path
            d="M 8 92 A 82 82 0 0 1 172 92"
            pathLength="100"
            fill="none"
            stroke="currentColor"
            strokeWidth={ARC_STROKE_WIDTH}
            strokeLinecap="round"
            className="text-zinc-100 dark:text-zinc-800"
          />
          {safeTotal > 0 && drawableSegments.map((segment) => {
            const percentage = Math.round((segment.value / safeTotal) * 100);
            const isHovered = hoveredSegmentId === segment.id;
            const isDimmed = hoveredSegmentId !== null && !isHovered;

            return (
              <Tooltip key={segment.id}>
                <TooltipTrigger
                  render={(
                    <path
                      d={createArcSegmentPath(segment.start, segment.length)}
                      fill="none"
                      stroke={segment.color}
                      strokeWidth={isHovered ? 10 : SEGMENT_STROKE_WIDTH}
                      strokeLinecap="round"
                      opacity={isDimmed ? 0.45 : 1}
                      aria-label={`${segment.label}: ${segment.value} de ${safeTotal}, ${percentage}%`}
                      onPointerEnter={() => setHoveredSegmentId(segment.id)}
                      onPointerLeave={() => setHoveredSegmentId(null)}
                      className="cursor-default transition-[stroke-width,opacity] duration-150 ease-out"
                    />
                  )}
                />
                <TooltipContent side="top" sideOffset={8}>
                  <span className="font-semibold">{segment.label}</span>
                  <span className="opacity-75">
                    {segment.value} de {safeTotal} · {percentage}%
                  </span>
                </TooltipContent>
              </Tooltip>
            );
          })}
        </svg>

        <div className="z-10 flex flex-col items-center pb-1">
          <strong className="text-3xl leading-none tracking-tight text-zinc-900 dark:text-zinc-100">
            {scoreLabel}
          </strong>
          <span className="mt-1 text-[10px] font-medium text-zinc-500 dark:text-zinc-400">
            {statusText}
          </span>
        </div>
      </div>

      <div className="mt-3 grid grid-cols-2 gap-2 border-t border-zinc-100 pt-3 sm:grid-cols-5 dark:border-zinc-800">
        {segments.map((segment) => (
          <div key={segment.id} className="flex min-w-0 flex-col items-center text-center">
            <span className="flex items-center gap-1 text-[10px] text-zinc-400 dark:text-zinc-500">
              <span
                className="h-1.5 w-1.5 shrink-0 rounded-full"
                style={{ backgroundColor: segment.color }}
              />
              <span className="truncate">{segment.label}</span>
            </span>
            <strong className="mt-0.5 text-xs text-zinc-900 dark:text-zinc-100">
              {segment.value}
            </strong>
          </div>
        ))}
        <div className="flex min-w-0 flex-col items-center text-center">
          <span className="text-[10px] text-zinc-400 dark:text-zinc-500">Total</span>
          <strong className="mt-0.5 text-xs text-zinc-900 dark:text-zinc-100">{safeTotal}</strong>
        </div>
      </div>
    </section>
  );
}

export default SegmentedRadialGaugeCard;
