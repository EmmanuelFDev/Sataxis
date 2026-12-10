import { cn } from "@/lib/utils";
import { Subtitle, Title } from "@/shared/ui/Typography";
import { useState, type ReactNode } from "react";

export type ActivityStreakTone =
  | "emerald"
  | "green"
  | "blue"
  | "rose"
  | "pink"
  | "red"
  | "purple"
  | "amber";

export interface ActivityStreakCardProps {
  title?: ReactNode;
  subtitle?: ReactNode;
  /** Array de niveles de actividad del 0 al 3 (o boolean) */
  activityLevels?: number[];
  /** Cantidad de bloques visibles */
  blockCount?: number;
  /** Tono de color ('emerald' | 'green' | 'blue' | 'rose' | 'pink' | 'red' | 'purple' | 'amber') */
  tone?: ActivityStreakTone;
  /** Callback para texto de tooltip personalizado */
  getTooltipText?: (level: number, index: number) => string;
  rightSlot?: ReactNode;
  className?: string;
}

const TONE_CLASSES: Record<
  ActivityStreakTone,
  {
    0: string;
    1: string;
    2: string;
    3: string;
  }
> = {
  emerald: {
    0: "bg-zinc-100 ",
    1: "bg-emerald-200/80 dark:bg-emerald-950/80",
    2: "bg-emerald-400/80 dark:bg-emerald-700/80",
    3: "bg-emerald-500 dark:bg-emerald-500",
  },
  green: {
    0: "bg-zinc-100 ",
    1: "bg-emerald-200/80 dark:bg-emerald-950/80",
    2: "bg-emerald-400/80 dark:bg-emerald-700/80",
    3: "bg-emerald-500 dark:bg-emerald-500",
  },
  blue: {
    0: "bg-zinc-100 ",
    1: "bg-blue-200/80 dark:bg-blue-900/60",
    2: "bg-blue-400/80 dark:bg-blue-700/80",
    3: "bg-blue-600 dark:bg-blue-500",
  },
  rose: {
    0: "bg-zinc-100 ",
    1: "bg-rose-200/80 dark:bg-rose-900/60",
    2: "bg-rose-400/80 dark:bg-rose-700/80",
    3: "bg-rose-500 dark:bg-rose-500",
  },
  pink: {
    0: "bg-zinc-100 ",
    1: "bg-pink-200/80 dark:bg-pink-900/60",
    2: "bg-pink-400/80 dark:bg-pink-700/80",
    3: "bg-pink-500 dark:bg-pink-500",
  },
  red: {
    0: "bg-zinc-100 ",
    1: "bg-red-200/80 dark:bg-red-900/60",
    2: "bg-red-400/80 dark:bg-red-700/80",
    3: "bg-red-500 dark:bg-red-500",
  },
  purple: {
    0: "bg-zinc-100 ",
    1: "bg-purple-200/80 dark:bg-purple-900/60",
    2: "bg-purple-400/80 dark:bg-purple-700/80",
    3: "bg-purple-500 dark:bg-purple-500",
  },
  amber: {
    0: "bg-zinc-100 ",
    1: "bg-amber-200/80 dark:bg-amber-900/60",
    2: "bg-amber-400/80 dark:bg-amber-700/80",
    3: "bg-amber-500 dark:bg-amber-500",
  },
};

/**
 * ActivityStreakCard: Indicador abierto de actividad reciente en bloques continuos (estilo Linear / GitHub / Raycast).
 * Título arriba, bloques de color con tooltip en hover y descripción explicativa abajo.
 */
export function ActivityStreakCard({
  title = "Actividad",
  subtitle,
  activityLevels = [1, 2, 3, 2, 0, 1, 3, 3, 2, 1, 2, 3, 1, 0, 2, 3, 2, 1, 3, 2],
  tone = "emerald",
  getTooltipText,
  rightSlot,
  className,
}: ActivityStreakCardProps) {
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);
  const palette = TONE_CLASSES[tone] ?? TONE_CLASSES.emerald;

  return (
    <div className={cn("flex flex-col gap-1.5 select-none", className)}>
      {/* 1. Header: Título a la izquierda, RightSlot a la derecha */}
      <div className="flex items-center justify-between pb-0.5 text-xs">
        <div className="flex items-center gap-1.5 min-w-0">
          {typeof title === "string" ? <Title>{title}</Title> : title}
        </div>
        {rightSlot && (
          <div className="shrink-0 text-zinc-500 dark:text-zinc-400 text-xs font-medium">
            {rightSlot}
          </div>
        )}
      </div>

      {/* 2. Bloques de Actividad con Hover y Tooltips flotantes */}
      <div className="flex items-center gap-1 overflow-visible py-1.5">
        {activityLevels.map((lvl, idx) => {
          const isHovered = hoveredIdx === idx;
          const blockColor =
            lvl === 0
              ? palette[0]
              : lvl === 1
                ? palette[1]
                : lvl === 2
                  ? palette[2]
                  : palette[3];

          const defaultTooltip = `Bloque ${idx + 1}: ${lvl === 0
            ? "Sin actividad"
            : lvl === 1
              ? "Actividad baja"
              : lvl === 2
                ? "Actividad media"
                : "Actividad alta"
            }`;

          const tooltipText = getTooltipText
            ? getTooltipText(lvl, idx)
            : defaultTooltip;

          return (
            <div
              key={idx}
              className={cn(
                "relative flex-1 flex items-center justify-center",
                isHovered && "z-40"
              )}
              onMouseEnter={() => setHoveredIdx(idx)}
              onMouseLeave={() => setHoveredIdx(null)}
            >
              {/* Tooltip flotante */}
              {isHovered && (
                <div
                  className={cn(
                    "absolute -top-7.5 z-50 px-2 py-0.5 text-[10px] font-bold text-white bg-zinc-900 dark:bg-zinc-100 dark:text-zinc-950 rounded shadow-md pointer-events-none whitespace-nowrap animate-in fade-in zoom-in-95 duration-150",
                    idx < 5
                      ? "left-0 translate-x-0"
                      : idx >= activityLevels.length - 5
                        ? "right-0 translate-x-0"
                        : "left-1/2 -translate-x-1/2"
                  )}
                >
                  {tooltipText}
                </div>
              )}

              {/* Bloque interactivo */}
              <span
                className={cn(
                  "h-3 w-full rounded-[3px] transition-all duration-150 cursor-pointer",
                  blockColor,
                  isHovered && "ring-2 ring-zinc-900 dark:ring-white scale-110 z-10"
                )}
              />
            </div>
          );
        })}
      </div>

      {/* 3. Subtítulo / Descripción explicativa abajo de los puntos */}
      {subtitle && (
        <div className="text-[11px] text-zinc-400 dark:text-zinc-500">
          {typeof subtitle === "string" ? <Subtitle size="xs">{subtitle}</Subtitle> : subtitle}
        </div>
      )}
    </div>
  );
}

export default ActivityStreakCard;
