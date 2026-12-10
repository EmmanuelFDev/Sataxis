import { cn } from "@/lib/utils";
import { UiTooltip, type UiTooltipPage } from "@/components/tooltip/tooltip";
import { useState, type CSSProperties, type ReactNode } from "react";

type HeatmapGridStyle = CSSProperties;

export type HeatmapTone =
  | "blue"
  | "emerald"
  | "green"
  | "rose"
  | "pink"
  | "red"
  | "purple"
  | "amber"
  | "yellow";

export interface HeatmapGridCardProps {
  /** Título de la tarjeta */
  title: string;
  /** Ícono opcional delante del título. */
  titleIcon?: ReactNode;
  /** Subtítulo opcional */
  description?: string;
  /** Etiquetas de columnas (Eje X, ej. ["M", "T", "W", "T", "F", "S", "S"]) */
  xLabels?: string[];
  /** Etiquetas de filas (Eje Y, ej. ["6am", "10am", "12am", "5pm", "8pm"]) */
  yLabels?: string[];
  /** Matriz de valores numéricos de [filas][columnas] con escala de 0 a 100 */
  matrix: number[][];
  /** Tono de color del gradiente ('blue' | 'emerald' | 'green' | 'rose' | 'pink' | 'red' | 'purple' | 'amber') */
  tone?: HeatmapTone;
  /** Valor mínimo de la leyenda (por defecto 0) */
  minLegend?: number | string;
  /** Valor máximo de la leyenda (por defecto 100) */
  maxLegend?: number | string;
  /** Callback para generar el tooltip al hacer hover */
  getTooltipText?: (rowIdx: number, colIdx: number, value: number) => string;
  /** Acción o badge en cabecera */
  headerRight?: ReactNode;
  /** Oculta los ejes para representar una colección en lugar de una serie temporal. */
  showAxes?: boolean;
  /** Cantidad de columnas del modo sin ejes. */
  columnCount?: number;
  /** Tamaño fijo opcional de cada celda en el modo sin ejes; evita estirar poblaciones pequeñas. */
  collectionCellSize?: number;
  fillCollectionWidth?: boolean;
  /** Cantidad real de celdas; evita representar los huecos de la última fila. */
  cellCount?: number;
  /** Tooltip paginado opcional por celda. */
  getTooltipPages?: (rowIdx: number, colIdx: number, value: number) => readonly UiTooltipPage[];
  /** Acción opcional al seleccionar una celda. */
  onCellClick?: (rowIdx: number, colIdx: number, value: number) => void;
  /** Clase visual opcional por celda. Si se informa, reemplaza la intensidad predeterminada. */
  getCellClassName?: (rowIdx: number, colIdx: number, value: number) => string | undefined;
  /** Etiqueta accesible opcional por celda. */
  getCellAriaLabel?: (rowIdx: number, colIdx: number, value: number) => string | undefined;
  /** Gradiente alternativo para la leyenda. */
  legendClassName?: string;
  /** Estado categórico para el valor cero, separado de la escala de intensidad. */
  zeroState?: { label: string; className: string };
  /** Reduce separaciones verticales sin alterar la estructura de la cuadrícula. */
  compact?: boolean;
  className?: string;
}

const TONE_CLASSES: Record<
  HeatmapTone,
  {
    gradient: string;
    bgBase: string;
    intensity: {
      80: string;
      60: string;
      40: string;
      20: string;
      0: string;
    };
  }
> = {
  blue: {
    gradient: "from-blue-100 via-blue-400 to-blue-800 dark:from-blue-950 dark:via-blue-600 dark:to-blue-400",
    bgBase: "bg-blue-600",
    intensity: {
      80: "bg-blue-800 dark:bg-blue-500",
      60: "bg-blue-600 dark:bg-blue-600",
      40: "bg-blue-400 dark:bg-blue-700",
      20: "bg-blue-200 dark:bg-blue-900/60",
      0: "bg-blue-100/80 dark:bg-blue-950/40",
    },
  },
  emerald: {
    gradient: "from-emerald-100 via-emerald-400 to-emerald-800 dark:from-emerald-950 dark:via-emerald-600 dark:to-emerald-400",
    bgBase: "bg-emerald-600",
    intensity: {
      80: "bg-emerald-800 dark:bg-emerald-500",
      60: "bg-emerald-600 dark:bg-emerald-600",
      40: "bg-emerald-400 dark:bg-emerald-700",
      20: "bg-emerald-200 dark:bg-emerald-900/60",
      0: "bg-emerald-100/80 dark:bg-emerald-950/40",
    },
  },
  green: {
    gradient: "from-emerald-100 via-emerald-400 to-emerald-800 dark:from-emerald-950 dark:via-emerald-600 dark:to-emerald-400",
    bgBase: "bg-emerald-600",
    intensity: {
      80: "bg-emerald-800 dark:bg-emerald-500",
      60: "bg-emerald-600 dark:bg-emerald-600",
      40: "bg-emerald-400 dark:bg-emerald-700",
      20: "bg-emerald-200 dark:bg-emerald-900/60",
      0: "bg-emerald-100/80 dark:bg-emerald-950/40",
    },
  },
  rose: {
    gradient: "from-rose-100 via-rose-400 to-rose-800 dark:from-rose-950 dark:via-rose-600 dark:to-rose-400",
    bgBase: "bg-rose-600",
    intensity: {
      80: "bg-rose-800 dark:bg-rose-500",
      60: "bg-rose-600 dark:bg-rose-600",
      40: "bg-rose-400 dark:bg-rose-700",
      20: "bg-rose-200 dark:bg-rose-900/60",
      0: "bg-rose-100/80 dark:bg-rose-950/40",
    },
  },
  pink: {
    gradient: "from-pink-100 via-pink-400 to-pink-800 dark:from-pink-950 dark:via-pink-600 dark:to-pink-400",
    bgBase: "bg-pink-600",
    intensity: {
      80: "bg-pink-800 dark:bg-pink-500",
      60: "bg-pink-600 dark:bg-pink-600",
      40: "bg-pink-400 dark:bg-pink-700",
      20: "bg-pink-200 dark:bg-pink-900/60",
      0: "bg-pink-100/80 dark:bg-pink-950/40",
    },
  },
  red: {
    gradient: "from-red-100 via-red-500 to-red-900 dark:from-red-950 dark:via-red-600 dark:to-red-400",
    bgBase: "bg-red-600",
    intensity: {
      80: "bg-red-800 dark:bg-red-500",
      60: "bg-red-600 dark:bg-red-600",
      40: "bg-red-400 dark:bg-red-700",
      20: "bg-red-200 dark:bg-red-900/60",
      0: "bg-red-100/80 dark:bg-red-950/40",
    },
  },
  purple: {
    gradient: "from-purple-100 via-purple-400 to-purple-800 dark:from-purple-950 dark:via-purple-600 dark:to-purple-400",
    bgBase: "bg-purple-600",
    intensity: {
      80: "bg-purple-800 dark:bg-purple-500",
      60: "bg-purple-600 dark:bg-purple-600",
      40: "bg-purple-400 dark:bg-purple-700",
      20: "bg-purple-200 dark:bg-purple-900/60",
      0: "bg-purple-100/80 dark:bg-purple-950/40",
    },
  },
  amber: {
    gradient: "from-amber-100 via-amber-400 to-amber-800 dark:from-amber-950 dark:via-amber-600 dark:to-amber-400",
    bgBase: "bg-amber-600",
    intensity: {
      80: "bg-amber-800 dark:bg-amber-500",
      60: "bg-amber-600 dark:bg-amber-600",
      40: "bg-amber-400 dark:bg-amber-700",
      20: "bg-amber-200 dark:bg-amber-900/60",
      0: "bg-amber-100/80 dark:bg-amber-950/40",
    },
  },
  yellow: {
    gradient: "from-yellow-100 via-yellow-300 to-yellow-500 dark:from-yellow-950 dark:via-yellow-500 dark:to-yellow-300",
    bgBase: "bg-yellow-500",
    intensity: {
      80: "bg-yellow-500 dark:bg-yellow-300",
      60: "bg-yellow-400 dark:bg-yellow-400",
      40: "bg-yellow-300 dark:bg-yellow-500",
      20: "bg-yellow-200 dark:bg-yellow-700/70",
      0: "bg-yellow-100/80 dark:bg-yellow-950/40",
    },
  },
};

function getCellBackground(val: number, tone: HeatmapTone = "blue"): string {
  if (val <= 0) return "bg-zinc-100/60 /40";
  const cfg = TONE_CLASSES[tone] ?? TONE_CLASSES.blue;
  if (val > 80) return cfg.intensity[80];
  if (val > 60) return cfg.intensity[60];
  if (val > 40) return cfg.intensity[40];
  if (val > 20) return cfg.intensity[20];
  return cfg.intensity[0];
}

/**
 * HeatmapGridCard: Matriz de calor temporal (Hora x Día) con leyenda de gradiente e interacción tooltip.
 * Ideal para patrones horarios de actividad, anomalías de acceso o carga de servidores.
 */
export function HeatmapGridCard({
  title,
  titleIcon,
  description,
  xLabels = ["M", "T", "W", "T", "F", "S", "S"],
  yLabels = ["6am", "10am", "12am", "5pm", "8pm"],
  matrix,
  tone = "blue",
  minLegend = 0,
  maxLegend = 100,
  getTooltipText,
  headerRight,
  showAxes = true,
  columnCount = 7,
  collectionCellSize,
  fillCollectionWidth = false,
  cellCount,
  getTooltipPages,
  onCellClick,
  getCellClassName,
  getCellAriaLabel,
  legendClassName,
  zeroState,
  compact = false,
  className,
}: HeatmapGridCardProps) {
  const [hoveredCell, setHoveredCell] = useState<{
    r: number;
    c: number;
    val: number;
  } | null>(null);

  const cfg = TONE_CLASSES[tone] ?? TONE_CLASSES.blue;

  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className={cn("flex items-center justify-between text-xs", compact ? "mb-1 pb-1" : "mb-2 pb-2")}>
        <div>
          <div className="flex items-center gap-2">
            {titleIcon && <span className="inline-flex size-4 shrink-0 items-center justify-center text-primary-color">{titleIcon}</span>}
            <h3 className="m-0 text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100">
              {title}
            </h3>
          </div>
          {description && (
            <p className="text-[11px] text-zinc-500 dark:text-zinc-400 m-0 mt-0.5">
              {description}
            </p>
          )}
        </div>
        {headerRight}
      </div>

      {/* Heatmap Matrix */}
      <div className={cn("flex flex-col pt-1", compact ? "gap-1" : "gap-1.5")}>
        {yLabels.map((yLabel, rIdx) => {
          const rowValues = matrix[rIdx] ?? [];
          const gridStyle: HeatmapGridStyle = {
            gridTemplateColumns: collectionCellSize && !showAxes
              ? `repeat(${columnCount}, ${collectionCellSize}px)`
              : `repeat(${showAxes ? xLabels.length : columnCount}, minmax(0, 1fr))`,
          };

          return (
            <div key={rIdx} className="flex items-center gap-2">
              {/* Y-Axis Label (e.g. "6am", "10am") */}
              {showAxes && <span className="w-9 text-right text-[11px] font-medium text-zinc-500 dark:text-zinc-400 shrink-0">
                {yLabel}
              </span>}

              {/* Cells in this Row */}
              <div
                data-heatmap-grid
                className={cn(
                  "grid",
                  collectionCellSize && !showAxes
                    ? fillCollectionWidth ? "w-full" : "flex-none"
                    : "flex-1",
                  compact ? "gap-1" : "gap-1.5",
                )}
                style={gridStyle}
              >
                {Array.from({ length: showAxes ? xLabels.length : columnCount }, (_, cIdx) => {
                  const flatIndex = rIdx * columnCount + cIdx;
                  if (cellCount !== undefined && flatIndex >= cellCount) {
                    return <div key={cIdx} className="invisible aspect-square w-full" aria-hidden="true" />;
                  }
                  const val = rowValues[cIdx] ?? 0;
                  const isHovered =
                    hoveredCell?.r === rIdx && hoveredCell?.c === cIdx;

                  const cellBg = getCellClassName?.(rIdx, cIdx, val)
                    ?? (val <= 0 && zeroState ? zeroState.className : getCellBackground(val, tone));
                  const tooltipPages = getTooltipPages?.(rIdx, cIdx, val) ?? [];

                  const defaultTooltip = `${xLabels[cIdx]} ${yLabel}: ${val}% actividad`;
                  const tooltipText = getTooltipText
                    ? getTooltipText(rIdx, cIdx, val)
                    : defaultTooltip;

                  return (
                    <div
                      key={cIdx}
                      className={cn(
                        "relative flex w-full items-center justify-center justify-self-center",
                        isHovered && "z-40"
                      )}
                      style={fillCollectionWidth && collectionCellSize ? { maxWidth: collectionCellSize } : undefined}
                      onMouseEnter={() =>
                        setHoveredCell({ r: rIdx, c: cIdx, val })
                      }
                      onMouseLeave={() => setHoveredCell(null)}
                    >
                      {/* Floating Tooltip */}
                      {isHovered && tooltipPages.length === 0 && (
                        <div
                          className={cn(
                            "absolute -top-7.5 z-50 px-2 py-0.5 text-[10px] font-bold text-white bg-zinc-900 dark:bg-zinc-100 dark:text-zinc-950 rounded shadow-md pointer-events-none whitespace-nowrap animate-in fade-in zoom-in-95 duration-150",
                            cIdx <= 1
                              ? "left-0 translate-x-0"
                              : cIdx >= xLabels.length - 2
                                ? "right-0 translate-x-0"
                                : "left-1/2 -translate-x-1/2"
                          )}
                        >
                          {tooltipText}
                        </div>
                      )}

                      {/* Cell Block */}
                      {tooltipPages.length > 0 ? <UiTooltip
                        variant="popover"
                        pages={tooltipPages}
                        side="top"
                        align="center"
                        delay={120}
                        triggerClassName="block w-full"
                      ><div
                        role="button"
                        tabIndex={0}
                        aria-label={getCellAriaLabel?.(rIdx, cIdx, val)}
                        onClick={() => onCellClick?.(rIdx, cIdx, val)}
                        onKeyDown={event => {
                          if (event.key === "Enter" || event.key === " ") {
                            event.preventDefault();
                            onCellClick?.(rIdx, cIdx, val);
                          }
                        }}
                        className={cn(
                          "aspect-square transition-all duration-150 cursor-pointer",
                          "w-full rounded-[5px]",
                          cellBg,
                          isHovered && "scale-105"
                        )}
                      /></UiTooltip> : <div
                        role={onCellClick ? "button" : undefined}
                        tabIndex={onCellClick ? 0 : undefined}
                        aria-label={getCellAriaLabel?.(rIdx, cIdx, val)}
                        onClick={() => onCellClick?.(rIdx, cIdx, val)}
                        onKeyDown={event => {
                          if (event.key === "Enter" || event.key === " ") {
                            event.preventDefault();
                            onCellClick?.(rIdx, cIdx, val);
                          }
                        }}
                        className={cn(
                          "aspect-square transition-all duration-150 cursor-pointer",
                          "w-full rounded-[5px]",
                          cellBg,
                          isHovered && "ring-2 ring-zinc-900 dark:ring-white scale-105"
                        )}
                      />}
                    </div>
                  );
                })}
              </div>
            </div>
          );
        })}

        {/* X-Axis Bottom Labels (e.g. M, T, W, T, F, S, S) */}
        {showAxes && <div className="flex items-center gap-2 pt-1">
          <span className="w-9 shrink-0" />
          <div className="flex-1 grid grid-cols-7 gap-1.5">
            {xLabels.map((xLabel, idx) => (
              <span
                key={idx}
                className="text-center text-[11px] font-semibold text-zinc-500 dark:text-zinc-400"
              >
                {xLabel}
              </span>
            ))}
          </div>
        </div>}
      </div>

      {/* Bottom Gradient Legend: 0 [====] 100 */}
      <div className={cn("flex flex-wrap items-center justify-center gap-x-4 gap-y-2", compact ? "pt-2" : "pt-3")}>
        {zeroState && <span className="inline-flex items-center gap-1.5 text-[11px] font-medium text-secondary-color">
          <span className={cn("size-2.5 rounded-[3px]", zeroState.className)} aria-hidden="true" />
          {zeroState.label}
        </span>}
        <div className="flex items-center gap-2.5">
          <span className="text-[11px] font-bold text-zinc-700 dark:text-zinc-300">
            {minLegend}
          </span>
          <div
            className={cn(
              "w-36 h-2 rounded-full bg-gradient-to-r shadow-2xs",
              legendClassName ?? cfg.gradient
            )}
          />
          <span className="text-[11px] font-bold text-zinc-700 dark:text-zinc-300">
            {maxLegend}
          </span>
        </div>
      </div>
    </div>
  );
}

export default HeatmapGridCard;
