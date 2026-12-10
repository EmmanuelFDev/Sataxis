import { cn } from "@/lib/utils";
import { type ReactNode } from "react";

export interface RadialGaugeMetric {
  label: string;
  value: string | number;
  tone?: string;
}

export interface RadialGaugeCardProps {
  /** Título principal de la tarjeta */
  title: string;
  /** Subtítulo o descripción secundaria */
  description?: string;
  /** Valor numérico del score (0 a 100) */
  score: number;
  /** Etiqueta formateada del score (por defecto `${score}%`) */
  scoreLabel?: string;
  /** Texto descriptivo del estado (ej. "Excelente", "En Rango", "Crítico") */
  statusText?: string;
  /** Tono de color del arco */
  tone?: "emerald" | "amber" | "rose" | "blue";
  /** Métricas de desglose inferiores */
  metrics?: RadialGaugeMetric[];
  /** Badge o acción superior derecha */
  headerRight?: ReactNode;
  className?: string;
}

const TONE_COLORS = {
  emerald: {
    stroke: "#10b981",
    tagTone: "emerald" as const,
  },
  amber: {
    stroke: "#f59e0b",
    tagTone: "amber" as const,
  },
  rose: {
    stroke: "#f43f5e",
    tagTone: "rose" as const,
  },
  blue: {
    stroke: "#3b82f6",
    tagTone: "blue" as const,
  },
};

/**
 * RadialGaugeCard: Medidor radial en semi-arco circular (SVG puro) para índices de salud, scoring o porcentajes de cumplimiento.
 * Cero dependencias externas, cálculo trigonométrico exacto y métricas de soporte en cuadrícula inferior.
 */
export function RadialGaugeCard({
  title,
  description,
  score,
  scoreLabel,
  statusText = "En rango operativo",
  tone = "emerald",
  metrics = [],
  headerRight,
  className,
}: RadialGaugeCardProps) {
  const clampedScore = Math.min(100, Math.max(0, score));
  const cfg = TONE_COLORS[tone] ?? TONE_COLORS.emerald;

  // Parámetros del semi-círculo de 180°
  const size = 180;
  const strokeWidth = 12;
  const radius = (size - strokeWidth) / 2;
  const center = size / 2;
  const circumference = Math.PI * radius; // Longitud del semi-arco
  const strokeDashoffset = circumference - (clampedScore / 100) * circumference;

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

      {/* Radial Semi-Arc Visualizer */}
      <div className="flex flex-col items-center justify-center pt-2 pb-1 relative">
        <div className="relative w-[180px] h-[100px] flex items-end justify-center overflow-hidden">
          <svg
            width={size}
            height={size}
            className="absolute top-0 transform -rotate-180"
          >
            {/* Background Track */}
            <circle
              cx={center}
              cy={center}
              r={radius}
              fill="transparent"
              stroke="currentColor"
              className="text-zinc-100 dark:text-zinc-800"
              strokeWidth={strokeWidth}
              strokeDasharray={`${circumference} ${circumference}`}
              strokeLinecap="round"
            />

            {/* Un valor cero no debe dejar visibles los extremos redondeados del arco. */}
            {clampedScore > 0 && (
              <circle
                cx={center}
                cy={center}
                r={radius}
                fill="transparent"
                stroke={cfg.stroke}
                strokeWidth={strokeWidth}
                strokeDasharray={`${circumference} ${circumference}`}
                strokeDashoffset={strokeDashoffset}
                strokeLinecap="round"
                className="transition-all duration-700 ease-out"
              />
            )}
          </svg>

          {/* Central Score Typography */}
          <div className="flex flex-col items-center justify-center pb-1 z-10">
            <span className="text-3xl font-bold tracking-tight text-zinc-900 dark:text-zinc-100 leading-none">
              {scoreLabel ?? `${clampedScore}%`}
            </span>
            {statusText && (
              <span className="text-[10px] font-medium text-zinc-500 dark:text-zinc-400 mt-1">
                {statusText}
              </span>
            )}
          </div>
        </div>
      </div>

      {/* Contributing Metrics Breakdown */}
      {metrics.length > 0 && (
        <div className="grid grid-cols-3 gap-2 pt-3 mt-3 border-t border-zinc-100 text-center">
          {metrics.map((m, idx) => (
            <div key={idx} className="flex flex-col">
              <span className="text-[10px] text-zinc-400 dark:text-zinc-500 truncate">
                {m.label}
              </span>
              <span className="text-xs font-bold text-zinc-900 dark:text-zinc-100 mt-0.5">
                {m.value}
              </span>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

export default RadialGaugeCard;
