import { cn } from "@/lib/utils";
import { ArrowUpRight } from "lucide-react";
import { type ReactNode } from "react";
import { Link } from "react-router-dom";

export interface FunnelCategoryItem {
  id?: string | number;
  label: string;
  value: number;
  colorClassName: string;
  percentage?: number;
}

export interface SegmentedFunnelCardProps {
  /** Título principal */
  title: string;
  /** Subtítulo o descriptor secundario */
  subtitle?: string;
  /** Badge o píldora auxiliar en el header */
  badge?: ReactNode;
  /** Total global explícito */
  total?: number;
  /** Categorías que componen la barra segmentada */
  categories: FunnelCategoryItem[];
  /** Alerta o pie informativo opcional */
  footerAlert?: {
    icon?: ReactNode;
    text: string;
    actionLabel?: string;
    onAction?: () => void;
  };
  /** Enlace de navegación opcional */
  to?: string;
  className?: string;
}

/**
 * SegmentedFunnelCard: Componente agnóstico para visualizar embudos y distribuciones proporcionales segmentadas.
 * Barra apilada continua con desglose en cuadrícula inferior y soporte para footer de alerta.
 */
export function SegmentedFunnelCard({
  title,
  subtitle,
  badge,
  total,
  categories,
  footerAlert,
  to,
  className,
}: SegmentedFunnelCardProps) {
  const sumValues = categories.reduce((acc, c) => acc + (c.value || 0), 0);
  const calculatedTotal = total !== undefined ? total : sumValues;
  const safeTotal = Math.max(1, calculatedTotal);

  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className="flex items-start justify-between gap-2 pb-2.5 mb-3 border-b border-zinc-200/80 dark:border-zinc-800">
        <div>
          <h3 className="text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100 m-0">
            {title}
          </h3>
          {subtitle && (
            <p className="text-xs font-medium text-zinc-600 dark:text-zinc-300 m-0 mt-0.5 truncate">
              {subtitle}
            </p>
          )}
        </div>

        <div className="flex items-center gap-2 shrink-0">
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
        </div>
      </div>

      {/* Stacked Proportional Bar */}
      <div className="w-full my-2">
        <div className="w-full h-2 rounded-full overflow-hidden flex bg-zinc-100  gap-0.5 p-0.5">
          {categories.map((cat, idx) => {
            const pct =
              cat.percentage !== undefined
                ? cat.percentage
                : Math.round((cat.value / safeTotal) * 100);
            if (pct <= 0) return null;

            return (
              <div
                key={cat.id ?? idx}
                style={{ width: `${pct}%` }}
                title={`${cat.label}: ${cat.value} (${pct}%)`}
                className={cn("h-full rounded-full transition-all duration-500", cat.colorClassName)}
              />
            );
          })}
        </div>
      </div>

      {/* Grid of Categories */}
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-3">
        {categories.map((cat, idx) => {
          const pct =
            cat.percentage !== undefined
              ? cat.percentage
              : Math.round((cat.value / safeTotal) * 100);

          return (
            <div key={cat.id ?? idx} className="flex flex-col py-1">
              <div className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400">
                <span className={cn("w-2 h-2 rounded-full shrink-0", cat.colorClassName)} />
                <span className="truncate">{cat.label}</span>
              </div>
              <div className="flex items-baseline gap-1 mt-0.5 font-bold text-sm text-zinc-900 dark:text-zinc-100">
                <span>{cat.value}</span>
                <span className="text-[10px] font-normal text-zinc-400">({pct}%)</span>
              </div>
            </div>
          );
        })}
      </div>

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

export default SegmentedFunnelCard;
