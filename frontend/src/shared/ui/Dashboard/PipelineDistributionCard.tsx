import { type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { ArrowUpRight } from 'lucide-react';
import { cn } from '@/lib/utils';

const COMPACT_LABEL_PERCENTAGE = 8;

export interface PipelineSegment {
  id?: string | number;
  /** Etiqueta visible debajo de la barra */
  label: string;
  /** Valor numérico del segmento */
  value: number;
  /** Clases de color Tailwind para el fondo de la barra (e.g. 'bg-emerald-400') */
  colorClassName?: string;
  /** Si no se provee color, se aplica el color neutro */
  muted?: boolean;
  /** Link opcional al hacer clic en el segmento */
  to?: string;
  /** Callback al hacer clic */
  onClick?: () => void;
}

export interface PipelineDistributionCardProps {
  /** Título del card */
  title: string;
  /** Texto meta alineado a la derecha del título (e.g. "Average approval 8.4 days") */
  meta?: ReactNode;
  /** Link de acción en el extremo derecho del header */
  to?: string;
  /** Estado asociado a la entrada de React Router del header. */
  state?: unknown;
  /** Label del link de acción */
  actionLabel?: string;
  /** Segmentos de la pipeline */
  items: PipelineSegment[];
  totalItem?: PipelineSegment;
  /** Total global explícito (si no, se calcula sumando values) */
  total?: number;
  /** Altura de las barras en px (default 36) */
  barHeight?: number;
  /** Gap entre barras en px (default 6) */
  gap?: number;
  /** Radio de borde de las barras (clases Tailwind, default 'rounded-xl') */
  barRadius?: string;
  /** Texto cuando no hay datos */
  emptyText?: string;
  className?: string;

  showFooter?: boolean;
}

/**
 * PipelineDistributionCard
 *
 * Visualización de pipeline horizontal: barras anchas proporcionales,
 * con valor y label debajo de cada segmento. Inspirado en el estilo
 * "Project pipeline" con barras gruesas y tipografía grande.
 *
 * Totalmente agnóstico a los datos — solo recibe `items[]`.
 */
export function PipelineDistributionCard({
  title,
  meta,
  to,
  state,
  actionLabel = 'Abrir',
  items,
  total,
  barHeight = 36,
  gap = 5,
  barRadius = 'rounded-xl',
  totalItem,
  emptyText = 'Sin datos registrados',
  className,
  showFooter = true,
}: PipelineDistributionCardProps) {
  const sumValues = items.reduce((acc, item) => acc + (item.value ?? 0), 0);
  const safeTotal = Math.max(1, total ?? sumValues);
  const hasData = sumValues > 0;
  const visibleItems = items.filter((item) => item.value > 0);

  return (
    <div className={cn('flex flex-col gap-4 select-none', className)}>
      {/* Header */}
      <div className="flex items-center justify-between gap-3">
        <span className="text-sm font-semibold text-primary-color tracking-tight">
          {title}
        </span>
        <div className="flex items-center gap-1">
          {meta && (
            <span className="text-xs text-secondary-color font-medium whitespace-nowrap">
              {meta}
            </span>
          )}

          {to ? (
            <Link
              to={to}
              state={state}
              className="group flex items-center justify-center gap-0 pl-1 text-primary-color"
            >
              {actionLabel && (
                <span className="text-xs font-bold whitespace-nowrap group-hover:underline">
                  {actionLabel}
                </span>
              )}
              <span className="flex size-7 items-center justify-center rounded-full transition-colors">
                <ArrowUpRight className="size-3.5 text-zinc-600" />
              </span>
            </Link>
          ) : actionLabel ? (
            <span className="text-xs font-bold text-primary-color whitespace-nowrap">
              {actionLabel}
            </span>
          ) : null}
        </div>
      </div>

      {/* Barras */}
      {!hasData ? (
        <div className="flex items-center justify-center h-16 text-xs text-placeholder-color">
          {!totalItem && <span>{emptyText}</span>}
          {totalItem && totalItem.value > 0 && [totalItem].map((item, idx) => {
            const pct = ((item.value ?? 0) / safeTotal) * 100;
            const isCompact = pct < COMPACT_LABEL_PERCENTAGE;
            const colorClass = item.muted || !item.colorClassName
              ? 'bg-zinc-200 dark:bg-zinc-700'
              : item.colorClassName;
            const expandedContent = isCompact ? (
              <span className="pointer-events-none absolute bottom-[calc(100%+0.5rem)] left-0 z-50 block w-max rounded-lg bg-zinc-950 px-3 py-2 text-xs font-semibold whitespace-nowrap text-white opacity-0 scale-95 shadow-lg transition-[opacity,transform] duration-150 group-hover:opacity-100 group-hover:scale-100">
                {item.value} · {item.label}
              </span>
            ) : null;
            const barContent = (
              <div
                key={item.id ?? idx}
                className={cn(
                  'group relative transition-all duration-500 ease-out hover:z-30',
                  barRadius,
                  colorClass,
                  (item.to || item.onClick) && 'cursor-pointer hover:brightness-95 active:scale-[0.98]',
                )}
                style={{ width: `${pct}%`, minWidth: item.value > 0 ? 8 : 0, height: '100%' }}
                onClick={item.onClick}
              >
                {expandedContent}
              </div>
            );

            return item.to ? (
              <Link key={item.id ?? idx} to={item.to} style={{ width: `${pct}%`, minWidth: item.value > 0 ? 8 : 0 }}>
                <div className={cn('group relative size-full transition-all duration-500 hover:z-30', barRadius, colorClass, 'hover:brightness-95 active:scale-[0.98]')}>
                  {expandedContent}
                </div>
              </Link>
            ) : barContent;
          })}
        </div>
      ) : (
        <>
          {/* Fila de barras horizontales */}
          <div
            className="flex w-full"
            style={{ gap, height: barHeight }}
          >
            {visibleItems.map((item, idx) => {
              const pct = ((item.value ?? 0) / safeTotal) * 100;
              const isCompact = pct < COMPACT_LABEL_PERCENTAGE;
              const expandsFromRight = idx >= visibleItems.length - 2;
              const colorClass = item.muted || !item.colorClassName
                ? 'bg-zinc-200 dark:bg-zinc-700'
                : item.colorClassName;
              const expandedContent = isCompact ? (
                <span
                  className={cn(
                    'pointer-events-none absolute bottom-[calc(100%+0.5rem)] z-50 block w-max rounded-lg bg-zinc-950 px-3 py-2 text-xs font-semibold whitespace-nowrap text-white opacity-0 scale-95 shadow-lg transition-[opacity,transform] duration-150 group-hover:opacity-100 group-hover:scale-100',
                    expandsFromRight ? 'right-0' : 'left-0',
                  )}
                >
                  {item.value} · {item.label}
                </span>
              ) : null;
              const barContent = (
                <div
                  key={item.id ?? idx}
                  className={cn(
                    'group relative transition-all duration-500 ease-out hover:z-30',
                    barRadius,
                    colorClass,
                    (item.to || item.onClick) && 'cursor-pointer hover:brightness-95 active:scale-[0.98]',
                  )}
                  style={{ width: `${pct}%`, minWidth: item.value > 0 ? 8 : 0, height: '100%' }}
                  onClick={item.onClick}
                >
                  {expandedContent}
                </div>
              );

              return item.to ? (
                <Link key={item.id ?? idx} to={item.to} style={{ width: `${pct}%`, minWidth: item.value > 0 ? 8 : 0 }}>
                  <div className={cn('group relative size-full transition-all duration-500 hover:z-30', barRadius, colorClass, 'hover:brightness-95 active:scale-[0.98]')}>
                    {expandedContent}
                  </div>
                </Link>
              ) : barContent;
            })}
          </div>

          {/* Fila de labels y valores */}
          <div className="flex w-full" style={{ gap }}>
            {visibleItems.map((item, idx) => {
              const pct = ((item.value ?? 0) / safeTotal) * 100;
              const isCompact = pct < COMPACT_LABEL_PERCENTAGE;
              return (
                <div
                  key={item.id ?? idx}
                  className="group relative flex flex-col gap-0.5 overflow-visible transition-[width] duration-500 ease-out"
                  style={{ width: `${pct}%`, minWidth: item.value > 0 ? 8 : 0 }}
                >
                  <span className="text-sm font-bold text-primary-color tabular-nums leading-none">
                    {item.value}
                  </span>
                  {isCompact ? (
                    <span className="text-[11px] text-secondary-color leading-none uppercase">
                      {item.label.charAt(0)}
                    </span>
                  ) : (
                    <span className="text-[11px] text-secondary-color whitespace-nowrap leading-none">
                      {item.label}
                    </span>
                  )}
                </div>
              );
            })}
          </div>


        </>
      )}
      {/* Leyenda: dot de color + label */}
      {showFooter && (
        <div className="flex flex-wrap gap-x-4 pt-3 gap-y-1.5 border-t border-soft">
          {items.map((item, idx) => {
            const dotColor = item.muted || !item.colorClassName
              ? 'bg-zinc-300 dark:bg-zinc-600'
              : item.colorClassName;
            return (
              <div key={item.id ?? idx} className="flex items-center gap-1.5">
                <span className={cn('size-2 rounded-full shrink-0', dotColor)} />
                <span className="text-[11px] text-secondary-color leading-none">
                  {item.label}
                </span>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

export default PipelineDistributionCard;
