import React, { useEffect, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { ArrowUpRight } from "lucide-react";
import { cn } from "@/lib/utils";
import { DashboardSectionHeader } from "./DashboardSectionHeader";
import { UiTooltip } from "@/components/tooltip/tooltip";
import { AnimatedNumber } from '@/shared/ui/AnimatedNumber/AnimatedNumber';

export interface DistributionSegment {
  id?: string | number;
  label: string;
  value: number;
  colorClassName: string;
  percentage?: number;
  /** Explicación del indicador, disponible al apuntar o enfocar su leyenda. */
  tooltip?: string;
  to?: string;
  onClick?: () => void;
  /** Permite mantener segmentos neutros visibles mientras los colores cargan. */
  animate?: boolean;
}

export interface DistributionProgressCardProps {
  /** Título principal de la distribución */
  title: string;
  /** Subtítulo o descripción secundaria */
  description?: string;
  /** Badge o píldora auxiliar en el header */
  badge?: ReactNode;
  /** Icono presentado junto al título, antes del texto. */
  titleIcon?: ReactNode;
  /** Presenta el total como texto secundario a la derecha en vez de una píldora. */
  totalAsAction?: boolean;
  /** Total global explícito (si no se define, se calcula sumando los segmentos) */
  total?: number | string;
  /** Lista de segmentos con valor y color */
  items: DistributionSegment[];
  /** Disposición visual de la leyenda: 'grid' (bloques de métrica) o 'list' (filas compactas) */
  layout?: "grid" | "list";
  /** Alerta o pie informativo opcional */
  footerAlert?: {
    icon?: ReactNode;
    text: string;
    actionLabel?: string;
    onAction?: () => void;
  };
  /** Enlace de navegación opcional */
  to?: string;
  /** Texto mostrado cuando no hay datos */
  emptyText?: string;
  /** Renderizador personalizado opcional */
  renderItem?: (item: DistributionSegment, percentage: number) => ReactNode;
  /** Habilita tooltip y énfasis visual al recorrer los segmentos de la barra. */
  interactiveSegments?: boolean;
  /** Anima los segmentos desde cero hasta su proporción final al montar la distribución. */
  animateSegments?: boolean;
  className?: string;
}

/**
 * DistributionProgressCard: Componente agnóstico para visualizar distribuciones porcentuales y ratios multi-segmento.
 * Barra continua apilada con cálculo automático de porcentajes y leyenda en cuadrícula o lista compacta.
 */
export function DistributionProgressCard({
  title,
  description,
  badge,
  titleIcon,
  totalAsAction = false,
  total,
  items,
  layout = "grid",
  footerAlert,
  to,
  emptyText = "Sin datos registrados",
  renderItem,
  interactiveSegments = false,
  animateSegments = false,
  className,
}: DistributionProgressCardProps) {
  const [segmentsReady, setSegmentsReady] = useState(!animateSegments);
  useEffect(() => {
    if (!animateSegments) {
      setSegmentsReady(true);
      return;
    }
    setSegmentsReady(false);
    const frame = window.requestAnimationFrame(() => setSegmentsReady(true));
    return () => window.cancelAnimationFrame(frame);
  }, [animateSegments]);
  const sumValues = items.reduce((acc, item) => acc + (item.value || 0), 0);
  const calculatedTotal = typeof total === "number" ? total : sumValues;
  const safeTotal = Math.max(1, calculatedTotal);

  return (
    <div className={cn("flex flex-col select-none", className)}>
      <DashboardSectionHeader
        title={titleIcon ? <span className="inline-flex min-w-0 items-center gap-2">
          <span className="inline-flex shrink-0 text-primary-color" aria-hidden="true">{titleIcon}</span>
          <span className="truncate">{title}</span>
        </span> : title}
        description={description}
        meta={
          typeof total === "string" && !totalAsAction ? (
            <span className="rounded-full bg-zinc-100 px-2 py-0.5 text-xs font-semibold text-zinc-600  dark:text-zinc-400">
              {total}
            </span>
          ) : undefined
        }
        actions={
          <>
            {typeof total === "string" && totalAsAction && (
              <span className="text-xs font-normal text-secondary-color">{total}</span>
            )}
            {badge}
            {to && (
              <Link
                to={to}
                className="text-xs font-medium text-zinc-500 hover:text-zinc-900 dark:hover:text-zinc-100 flex items-center gap-0.5 no-underline"
              >
                <span>Detalle</span>
                <ArrowUpRight className="w-3.5 h-3.5" />
              </Link>
            )}
          </>
        }
      />

      {/* Multi-segment Stacked Bar */}
      {calculatedTotal > 0 ? (
        <div className="w-full my-2">
          <div className={cn(
            "w-full h-2 rounded-full flex bg-zinc-100  gap-0.5 p-0.5",
            interactiveSegments ? "overflow-visible" : "overflow-hidden",
          )}>
            {items.map((item, idx) => {
              const pct =
                item.percentage !== undefined
                  ? item.percentage
                  : Math.round(((item.value || 0) / safeTotal) * 100);
              if (pct <= 0) return null;

              const segmentLabel = `${item.label}: ${item.value} (${pct}%)`;
              const segmentScale = !animateSegments || item.animate === false || segmentsReady ? 1 : 0;
              const segmentClassName = cn(
                "h-full w-full origin-left rounded-full transition-transform duration-[2100ms] motion-reduce:transition-none",
                item.colorClassName,
              );

              if (interactiveSegments) {
                return (
                  <div key={item.id ?? idx} style={{ width: `${pct}%` }} className="group/segment relative h-full min-w-0 hover:z-10">
                    <UiTooltip
                      text={`${segmentLabel}${item.tooltip ? `. ${item.tooltip}` : ''}`}
                      side="top"
                      align="center"
                      delay={100}
                      triggerClassName="block h-full w-full"
                    >
                      <div
                        tabIndex={0}
                        aria-label={segmentLabel}
                        className="relative z-0 h-full w-full transition-[transform,box-shadow] duration-150 ease-out group-hover/segment:scale-x-[1.03] group-hover/segment:scale-y-150 group-hover/segment:ring-1 group-hover/segment:ring-white group-hover/segment:shadow-sm"
                      >
                        <div
                          className={segmentClassName}
                          style={{
                            transform: `scaleX(${segmentScale})`,
                            transitionTimingFunction: 'cubic-bezier(0.7, 0, 0.84, 0)',
                          }}
                        />
                      </div>
                    </UiTooltip>
                  </div>
                );
              }

              return (
                <div
                  key={item.id ?? idx}
                  style={{
                    width: `${pct}%`,
                    transform: `scaleX(${segmentScale})`,
                    transformOrigin: 'left',
                    transitionTimingFunction: 'cubic-bezier(0.7, 0, 0.84, 0)',
                  }}
                  title={`${segmentLabel}${item.tooltip ? `\n${item.tooltip}` : ''}`}
                  className={cn("h-full rounded-full transition-transform duration-[2100ms] motion-reduce:transition-none", item.colorClassName)}
                />
              );
            })}
          </div>
        </div>
      ) : null}

      {/* Legend / Breakdown Layouts */}
      {items.length > 0 && calculatedTotal > 0 ? (
        layout === "grid" ? (
          /* Grid Layout (ej. 4 columnas con métricas en bloque) */
          <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-3">
            {items.map((item, idx) => {
              const pct =
                item.percentage !== undefined
                  ? item.percentage
                  : Math.round(((item.value || 0) / safeTotal) * 100);

              if (renderItem) {
                return <React.Fragment key={item.id ?? idx}>{renderItem(item, pct)}</React.Fragment>;
              }

              const colContent = (
                <div
                  className={cn(
                    "flex flex-col py-1 transition-colors",
                    (item.to || item.onClick) && "cursor-pointer group"
                  )}
                  onClick={item.onClick}
                  tabIndex={item.tooltip ? 0 : undefined}
                >
                  <div className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400">
                    <span className={cn("w-2 h-2 rounded-full shrink-0", item.colorClassName)} />
                    <span className="truncate group-hover:text-zinc-900 dark:group-hover:text-zinc-100 transition-colors">
                      {item.label}
                    </span>
                  </div>
                  <div className="flex items-baseline gap-1 mt-0.5 font-bold text-sm text-zinc-900 dark:text-zinc-100">
                    <AnimatedNumber value={item.value} duration={animateSegments ? 1900 : 0}
                      initialValue={animateSegments ? 0 : item.value} />
                    <span className="text-[10px] font-normal text-zinc-400">({pct}%)</span>
                  </div>
                </div>
              );
              const col = item.tooltip
                ? <UiTooltip text={item.tooltip} triggerClassName="w-full" side="top" align="start">{colContent}</UiTooltip>
                : colContent;

              if (item.to) {
                return (
                  <Link key={item.id ?? idx} to={item.to} className="no-underline text-inherit block">
                    {col}
                  </Link>
                );
              }

              return <React.Fragment key={item.id ?? idx}>{col}</React.Fragment>;
            })}
          </div>
        ) : (
          /* List Layout (2 columnas con filas compactas) */
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-4 gap-y-2 pt-3 border-t border-zinc-100 dark:border-zinc-800">
            {items.map((item, idx) => {
              const pct =
                item.percentage !== undefined
                  ? item.percentage
                  : Math.round(((item.value || 0) / safeTotal) * 100);

              if (renderItem) {
                return <React.Fragment key={item.id ?? idx}>{renderItem(item, pct)}</React.Fragment>;
              }

              const row = (
                <div
                  className="flex items-center justify-between text-xs py-0.5 hover:bg-zinc-50 dark:hover:bg-zinc-900 rounded-md px-1.5 -mx-1.5 transition-colors cursor-default"
                  onClick={item.onClick}
                  tabIndex={item.tooltip ? 0 : undefined}
                >
                  <div className="flex items-center gap-1.5 min-w-0">
                    <span className={cn("w-2 h-2 rounded-full shrink-0", item.colorClassName)} />
                    <span className="text-zinc-600 dark:text-zinc-400 truncate font-medium">
                      {item.label}
                    </span>
                  </div>
                  <div className="flex items-center gap-1 shrink-0 font-semibold text-zinc-900 dark:text-zinc-100">
                    <AnimatedNumber value={item.value} duration={animateSegments ? 1900 : 0}
                      initialValue={animateSegments ? 0 : item.value} />
                    <span className="text-[11px] font-normal text-zinc-400 dark:text-zinc-500">
                      ({pct}%)
                    </span>
                  </div>
                </div>
              );
              const rowContent = item.tooltip
                ? <UiTooltip text={item.tooltip} triggerClassName="w-full" side="top" align="start">{row}</UiTooltip>
                : row;

              if (item.to) {
                return (
                  <Link key={item.id ?? idx} to={item.to} className="no-underline text-inherit">
                    {rowContent}
                  </Link>
                );
              }

              return <React.Fragment key={item.id ?? idx}>{rowContent}</React.Fragment>;
            })}
          </div>
        )
      ) : (
        <div className="py-4 text-center text-xs text-zinc-400 dark:text-zinc-500">
          {emptyText}
        </div>
      )}

      {/* Footer Alert */}
      {footerAlert && (
        <div className="mt-3 pt-2.5 border-t border-zinc-100 dark:border-zinc-800 flex items-center justify-between text-xs text-zinc-600 dark:text-zinc-400">
          <div className="flex items-center gap-1.5 min-w-0">
            {footerAlert.icon && <span className="shrink-0">{footerAlert.icon}</span>}
            <span className="font-medium truncate">{footerAlert.text}</span>
          </div>
          {footerAlert.actionLabel && (
            <button
              type="button"
              onClick={footerAlert.onAction}
              className="text-[11px] font-medium text-blue-600 dark:text-blue-400 hover:underline cursor-pointer bg-transparent border-0 p-0 shrink-0 ml-2"
            >
              {footerAlert.actionLabel}
            </button>
          )}
        </div>
      )}
    </div>
  );
}

export const SegmentedFunnelCard = DistributionProgressCard;
export default DistributionProgressCard;
