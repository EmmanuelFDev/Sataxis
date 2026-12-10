import { createContext, ReactNode, useContext } from 'react';
import { cn } from '@/lib/utils';
import { UiTooltip, type UiTooltipPage } from '@/components/tooltip/tooltip';

export interface MiniCircularGaugeProps {
  /** Porcentaje de 0 a 100 */
  value: number;
  /** Tamaño en píxeles o clases (por defecto 16px / w-4 h-4) */
  size?: number;
  /** Grosor del trazo (por defecto 4) */
  strokeWidth?: number;
  /** Clase de color para el valor activo (por defecto stroke-emerald-500) */
  colorClass?: string;
  /** Clase de color para el riel inactivo (por defecto text-slate-200 dark:text-zinc-700) */
  trackColorClass?: string;
  className?: string;
  /** Si debe mostrar el valor porcentual centrado en el interior del círculo */
  showLabel?: boolean;
}

/**
 * Mini indicador circular de progreso para métricas compactas.
 */
export function MiniCircularGauge({
  value,
  size = 16,
  strokeWidth = 4,
  colorClass = 'stroke-emerald-500',
  trackColorClass = 'text-slate-200 dark:text-zinc-700 stroke-current',
  className,
  showLabel = false,
}: MiniCircularGaugeProps) {
  const clamped = Math.max(0, Math.min(100, isNaN(value) ? 0 : value));

  return (
    <svg
      style={{ width: size, height: size }}
      className={cn('shrink-0', className)}
      viewBox="0 0 36 36"
    >
      <g transform="rotate(-90 18 18)">
        <path
          className={trackColorClass}
          strokeWidth={strokeWidth}
          fill="none"
          d="M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831"
        />
        {clamped > 0 && (
          <path
            className={colorClass}
            strokeDasharray={`${clamped}, 100`}
            strokeWidth={strokeWidth}
            strokeLinecap="round"
            fill="none"
            d="M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831"
          />
        )}
      </g>
      {showLabel && (
        <text
          x="18"
          y="18"
          textAnchor="middle"
          dominantBaseline="central"
          fill="currentColor"
          className="text-primary-color font-bold select-none pointer-events-none"
          style={{ fontSize: clamped === 100 ? '7.5px' : '9px' }}
        >
          {clamped}%
        </text>
      )}
    </svg>
  );
}

export interface KpiMetricItem {
  id?: string;
  /** Icono opcional que acompaña al label */
  icon?: ReactNode;
  /** Etiqueta superior del indicador (ej. "ACCESOS EVALUADOS", "HALLAZGOS") */
  label: ReactNode;
  /** Valor principal o composición (soporta string, números o JSX personalizados) */
  value: ReactNode;
  /** Elemento opcional a la izquierda del valor (ej. MiniCircularGauge o icono) */
  leading?: ReactNode;
  /** Elemento opcional a la derecha del valor */
  trailing?: ReactNode;
  /** Tooltip de ayuda contextual */
  tooltip?: ReactNode;
  tooltipTitle?: ReactNode;
  tooltipDescription?: ReactNode;
  /** Contenido explicativo paginado para métricas con más de una lectura útil. */
  tooltipPages?: readonly UiTooltipPage[];
  onClick?: () => void;
  className?: string;
}

export interface KpiStatusValueProps {
  label: ReactNode;
  qualifier?: ReactNode;
}

/**
 * Estado compacto para KPIs: mantiene el estado directo con énfasis y presenta
 * cualquier calificación agregada como contexto secundario, sin competir con él.
 */
export function KpiStatusValue({ label, qualifier }: KpiStatusValueProps) {
  return (
    <span className="inline-flex flex-wrap items-baseline gap-x-1 text-xs">
      <span className="font-semibold text-primary-color">{label}</span>
      {qualifier ? (
        <span className="font-normal text-secondary-color">{qualifier}</span>
      ) : null}
    </span>
  );
}

export interface KpiStripProps {
  items: KpiMetricItem[];
  gap?: string;
  className?: string;
  isLoading?: boolean;
  skeletonCount?: number;
  /** Renderiza cada métrica dentro de una tarjeta con borde sutil */
  bordered?: boolean;
  /** Clase común para homogeneizar las tarjetas de una tira concreta. */
  itemClassName?: string;
}

/**
 * Permite que un contenedor canónico, como DetailHeader.Kpis, defina la
 * presentación de todas las tiras de KPI anidadas sin repetir props en cada
 * drawer. `undefined` conserva el comportamiento independiente de KpiStrip.
 */
export const KpiStripBorderContext = createContext<boolean | undefined>(undefined);

/**
 * KpiStrip: Tira horizontal unificada y minimalista de indicadores (KPIs).
 * Diseñado para mostrar métricas compactas con etiquetas en mayúsculas, valores enriquecidos,
 * gauges circulares y tooltips explicativos.
 */
export function KpiStrip({
  items,
  gap = 'gap-8 sm:gap-12',
  className,
  isLoading = false,
  skeletonCount = 4,
  bordered,
  itemClassName,
}: KpiStripProps) {
  const inheritedBordered = useContext(KpiStripBorderContext);
  const resolvedBordered = inheritedBordered ?? bordered ?? false;

  if (isLoading) {
    return (
      <div className={cn('flex items-center flex-wrap  pt-2 flex-wrap pb-2 animate-pulse select-none', gap, className)}>
        {Array.from({ length: skeletonCount }).map((_, idx) => (
          <div
            key={idx}
            className={cn(
              'flex flex-col gap-1.5 min-w-[90px]',
              resolvedBordered && 'rounded-lg border border-soft bg-white px-3 py-1.5 dark:bg-zinc-900/80',
              itemClassName,
            )}
          >
            <div className="h-2.5 bg-zinc-200  rounded w-20" />
            <div className="h-4 bg-zinc-200  rounded w-28 mt-0.5" />
          </div>
        ))}
      </div>
    );
  }

  return (
    <div className={cn('flex items-center pt-2 flex-wrap pb-2', gap, className)}>
      {items.map((item, index) => {
        const key = item.id ?? (typeof item.label === 'string' ? item.label : index);

        const cardContent = (
          <div
            className={cn(
              'group select-none',
              resolvedBordered &&
              'px-3 py-1.5 rounded-lg border border-soft bg-white dark:bg-zinc-900/80 hover:bg-slate-50/80 dark:hover:bg-zinc-800/60 transition-all shadow-none min-w-[110px]',
              item.icon ? 'flex items-center gap-2.5' : 'flex flex-col gap-1',
              item.onClick ? 'cursor-pointer hover:opacity-85' : 'cursor-default',
              itemClassName,
              item.className
            )}
            onClick={item.onClick}
          >
            {item.icon && (
              <span className="text-placeholder-color group-hover:text-secondary-color transition-colors shrink-0 [&>svg]:size-4">
                {item.icon}
              </span>
            )}
            <div className="flex flex-col gap-1 min-w-0">
              <span className="text-[10px]  font-semibold tracking-wider text-secondary-color uppercase group-hover:text-primary-color transition-colors leading-none">
                {item.label}
              </span>
              <div className="flex items-center gap-2">
                {item.leading}
                <div className="flex items-baseline gap-1 text-sm leading-tight text-primary-color font-medium">
                  {item.value}
                  {item.trailing}
                </div>
              </div>
            </div>
          </div>
        );

        if (item.tooltipPages && item.tooltipPages.length > 0) {
          return (
            <UiTooltip
              key={key}
              side="bottom"
              align="start"
              pages={item.tooltipPages}
              variant="popover"
            >
              {cardContent}
            </UiTooltip>
          );
        }

        const resolvedTooltip = item.tooltip ?? (
          (item.tooltipTitle || item.tooltipDescription) ? (
            <div className="flex flex-col gap-1 p-2 max-w-[280px]">
              {item.tooltipTitle && (
                <span className="font-semibold text-primary-color text-xs">{item.tooltipTitle}</span>
              )}
              {item.tooltipDescription && (
                <span className="text-secondary-color text-xs leading-relaxed">
                  {item.tooltipDescription}
                </span>
              )}
            </div>
          ) : null
        );

        if (resolvedTooltip) {
          return (
            <UiTooltip
              key={key}
              side="bottom"
              align="start"
              text={resolvedTooltip}
            >
              {cardContent}
            </UiTooltip>
          );
        }

        return <div key={key}>{cardContent}</div>;
      })}
    </div>
  );
}

export default KpiStrip;
