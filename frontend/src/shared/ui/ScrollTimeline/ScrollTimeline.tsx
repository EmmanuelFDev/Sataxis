import type { ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { ScrollMask } from '@/shared/ui/ScrollMask';

export interface ScrollTimelineItem {
  id: string;
  title: string;
  description?: string;
  meta?: ReactNode;
  icon?: ReactNode;
  iconColor?: string;
  groupLabel?: string;
  status?: 'completed' | 'current' | 'pending';
}

export interface ScrollTimelineProps {
  eyebrow?: string;
  title?: string;
  description?: string;
  ariaLabel?: string;
  items: readonly ScrollTimelineItem[];
  activeStep?: number;
  maxHeight?: string | number;
  containedScroll?: boolean;
  className?: string;
  emptyState?: ReactNode;
}

/**
 * Timeline vertical estático con grupos de fecha, línea y bordes en --text-placeholder-color,
 * corte exacto en el paso actual y contenedor con ScrollMask.
 */
export function ScrollTimeline({
  eyebrow,
  title,
  description,
  ariaLabel,
  items,
  activeStep,
  maxHeight,
  containedScroll = true,
  className,
  emptyState,
}: ScrollTimelineProps) {
  const activeIndex = activeStep !== undefined
    ? Math.max(0, Math.min(activeStep, items.length - 1))
    : (items.findIndex(item => item.status === 'current') !== -1
      ? items.findIndex(item => item.status === 'current')
      : items.length - 1);

  const timeline = (
    <ol
      className="relative m-0 flex list-none flex-col p-0"
      aria-label={ariaLabel || 'Recorrido de la certificación'}
    >
      {items.map((item, index) => {
        const isCurrent = index === activeIndex;
        const hasLineToNext = index < activeIndex && index < items.length - 1;
        const prevItem = index > 0 ? items[index - 1] : undefined;
        const showGroupHeader = item.groupLabel && item.groupLabel !== prevItem?.groupLabel;

        return (
          <div key={`wrapper:${item.id}`} className="contents">
            {showGroupHeader && (
              <li className="list-none pb-3 pt-0" role="presentation">
                <span className="text-[11px] font-semibold uppercase tracking-wider text-blue-600">
                  {item.groupLabel}
                </span>
              </li>
            )}

            <li
              key={item.id}
              className="relative grid min-h-[8.5rem] grid-cols-[2rem_minmax(0,1fr)] gap-5 pb-28 last:pb-0"
              aria-current={isCurrent ? 'step' : undefined}
            >
              {hasLineToNext && (
                <span
                  aria-hidden="true"
                  className="absolute bottom-0 left-4 top-8 w-px -translate-x-1/2 bg-[#d4d4d8] dark:bg-zinc-700"
                />
              )}

              <div className="relative z-10 flex items-start justify-center pt-0.5">
                <div className={cn(
                  'flex size-8 items-center justify-center rounded-full border border-[#d4d4d8] bg-white text-secondary-color shadow-xs dark:border-zinc-700 dark:bg-zinc-900',
                  item.iconColor,
                )}>
                  {item.icon ?? (
                    <span className="text-sm font-semibold">
                      {index + 1}
                    </span>
                  )}
                </div>
              </div>

              <article className={cn('min-w-0 pt-1', index > activeIndex && 'opacity-60')}>
                <h4 className="m-0 text-sm font-semibold text-primary-color">
                  {item.title}
                </h4>
                {item.description && (
                  <p className="m-0 mt-1 text-sm leading-relaxed text-secondary-color">
                    {item.description}
                  </p>
                )}
                {item.meta && (
                  <div className="mt-1.5 text-xs font-normal text-secondary-color">
                    {item.meta}
                  </div>
                )}
              </article>
            </li>
          </div>
        );
      })}
    </ol>
  );

  return (
    <div className={cn('flex flex-col gap-2 w-full max-w-4xl ', className)}>
      {/* Título y descripción arriba */}
      {(title || eyebrow || description) && (
        <header className="flex flex-col gap-1">
          {eyebrow && (
            <span className="text-[11px] font-semibold uppercase tracking-wider text-secondary-color">
              {eyebrow}
            </span>
          )}
          {title && (
            <h3 className="text-base font-semibold text-primary-color m-0">
              {title}
            </h3>
          )}
          {description && (
            <p className="text-sm text-secondary-color m-0">
              {description}
            </p>
          )}
        </header>
      )}

      {items.length > 0 ? (
        containedScroll ? (
          <ScrollMask
            direction="vertical"
            maxHeight={maxHeight || '38rem'}
            className="w-full"
          >
            {timeline}
          </ScrollMask>
        ) : timeline
      ) : (
        emptyState ?? <p className="text-sm text-secondary-color">No hay eventos para mostrar.</p>
      )}
    </div>
  );
}
