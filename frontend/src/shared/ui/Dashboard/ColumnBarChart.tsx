import { cn } from "@/lib/utils";
import { useState, type ReactNode } from "react";

export interface ColumnBarItem {
  id?: string | number;
  label: string;
  value: number;
  tooltip?: string;
  colorClassName?: string;
}

export interface ColumnBarChartProps {
  /** Título de la tarjeta */
  title: string;
  /** Subtítulo o descripción secundaria */
  description?: string;
  /** Altura del área de barras en píxeles (por defecto 100) */
  height?: number;
  /** Datos de las columnas (ej. 7 días M, T, W, T, F, S, S) */
  items: ColumnBarItem[];
  /** Color principal de las barras */
  barColorClassName?: string;
  /** Acción o badge superior derecho */
  headerRight?: ReactNode;
  className?: string;
}

/**
 * ColumnBarChart: Gráfico de barras verticales/columnas minimalista (SVG/Flex).
 * Esquinas superiores redondeadas, línea base y etiquetas inferiores.
 */
export function ColumnBarChart({
  title,
  description,
  height = 100,
  items,
  barColorClassName = "bg-blue-600 dark:bg-blue-500",
  headerRight,
  className,
}: ColumnBarChartProps) {
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);
  const maxValue = Math.max(...items.map((it) => it.value || 0), 1);

  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className="flex items-center justify-between pb-2 mb-3 border-b border-zinc-200/80 dark:border-zinc-800 text-xs">
        <div>
          <h3 className="text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100 m-0">
            {title}
          </h3>
          {description && (
            <p className="text-[11px] text-zinc-500 dark:text-zinc-400 m-0 mt-0.5">
              {description}
            </p>
          )}
        </div>
        {headerRight}
      </div>

      {/* Chart Area */}
      <div className="flex flex-col pt-2">
        {/* Bars Container */}
        <div
          className="flex items-end justify-between gap-2.5 px-2 relative"
          style={{ height: `${height}px` }}
        >
          {items.map((item, idx) => {
            const pct = Math.min(100, Math.max(4, Math.round((item.value / maxValue) * 100)));
            const isHovered = hoveredIdx === idx;

            return (
              <div
                key={item.id ?? idx}
                className="flex-1 flex flex-col items-center justify-end h-full relative group cursor-pointer"
                onMouseEnter={() => setHoveredIdx(idx)}
                onMouseLeave={() => setHoveredIdx(null)}
              >
                {/* Floating Tooltip */}
                {isHovered && (
                  <div className="absolute -top-7 z-20 px-2 py-0.5 text-[10px] font-bold text-white bg-zinc-900 dark:bg-zinc-100 dark:text-zinc-950 rounded shadow-md pointer-events-none whitespace-nowrap animate-in fade-in zoom-in-95 duration-150">
                    {item.tooltip ?? `${item.label}: ${item.value}`}
                  </div>
                )}

                {/* The Column Bar */}
                <div
                  style={{ height: `${pct}%` }}
                  className={cn(
                    "w-full max-w-[28px] rounded-t-md transition-all duration-300",
                    item.colorClassName ?? barColorClassName,
                    isHovered && "brightness-110 shadow-sm"
                  )}
                />
              </div>
            );
          })}
        </div>

        {/* Baseline Divider */}
        <div className="w-full h-[1.5px] bg-zinc-300 dark:bg-zinc-700 mt-0.5" />

        {/* Bottom Labels */}
        <div className="flex items-center justify-between gap-2.5 px-2 pt-2">
          {items.map((item, idx) => (
            <span
              key={item.id ?? idx}
              className={cn(
                "flex-1 text-center text-xs font-semibold transition-colors",
                hoveredIdx === idx
                  ? "text-zinc-900 dark:text-zinc-100"
                  : "text-zinc-500 dark:text-zinc-400"
              )}
            >
              {item.label}
            </span>
          ))}
        </div>
      </div>
    </div>
  );
}

export default ColumnBarChart;
