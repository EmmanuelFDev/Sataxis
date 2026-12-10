import { cn } from "@/lib/utils";
import { ArrowUpRight } from "lucide-react";
import { type ReactNode } from "react";
import { Link } from "react-router-dom";

export interface ServiceMetricItem {
  label: string;
  value: string | number;
  tone?: "default" | "success" | "warning" | "error";
  description?: string;
}

export interface ServiceStatusCardProps {
  /** Título del servicio */
  title: string;
  /** Subtítulo o nombre secundario del nodo/servicio */
  subtitle?: string;
  /** Estado operativo actual */
  status: "online" | "running" | "paused" | "warning" | "error" | "offline";
  /** Etiqueta visible del estado (ej. "En línea", "Pausado", "99.9% Uptime") */
  statusLabel?: string;
  /** Texto de pie o timestamp de actividad */
  footerText?: string;
  /** Métricas en cuadrícula */
  metrics: ServiceMetricItem[];
  /** Acción principal interactiva (ej. botón pausar/reanudar o slot custom) */
  action?: ReactNode;
  /** Enlace a logs */
  logsUrl?: string;
  /** Enlace a monitor/dashboard detallado */
  monitorUrl?: string;
  className?: string;
}

/**
 * ServiceStatusCard: Tarjeta agnóstica para el monitoreo de estado de servicios, nodos y colas.
 * Indicador de pulso reactivo en tiempo real y cuadrícula adaptable de métricas operativas.
 */
export function ServiceStatusCard({
  title,
  subtitle,
  status = "online",
  statusLabel,
  footerText,
  metrics,
  action,
  logsUrl,
  monitorUrl,
  className,
}: ServiceStatusCardProps) {
  const isOnline = status === "online" || status === "running";
  const isPaused = status === "paused";
  const isWarning = status === "warning";
  const isError = status === "error";

  const resolvedStatusLabel =
    statusLabel ??
    (isOnline ? "En línea" : isPaused ? "Pausado" : isWarning ? "Advertencia" : isError ? "Error" : "Desconectado");

  return (
    <div
      className={cn(
        "flex flex-col justify-between rounded-xl border border-zinc-200/80 bg-white p-5 text-zinc-950 shadow-xs transition-all dark:border-zinc-800 dark:bg-zinc-950 dark:text-zinc-50 select-none",
        className
      )}
    >
      {/* Header with Pulse Status */}
      <div className="flex items-center justify-between gap-2 mb-3">
        <div>
          <h3 className="text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100 m-0">
            {title}
          </h3>
          {subtitle && (
            <p className="text-xs text-zinc-500 dark:text-zinc-400 m-0 mt-0.5">
              {subtitle}
            </p>
          )}
        </div>

        {/* Status indicator */}
        <div
          className={cn(
            "flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-medium border",
            isOnline && "bg-emerald-500/10 text-emerald-700  border-emerald-500/20",
            isPaused && "bg-amber-500/10 text-amber-700 dark:text-amber-400 border-amber-500/20",
            isWarning && "bg-amber-500/10 text-amber-700 dark:text-amber-400 border-amber-500/20",
            (isError || status === "offline") && "bg-rose-500/10 text-rose-700  border-rose-500/20"
          )}
        >
          <span
            className={cn(
              "w-1.5 h-1.5 rounded-full",
              isOnline && "bg-emerald-500 animate-pulse",
              isPaused && "bg-amber-500",
              isWarning && "bg-amber-500 animate-pulse",
              (isError || status === "offline") && "bg-rose-500 animate-ping"
            )}
          />
          <span>{resolvedStatusLabel}</span>
        </div>
      </div>

      {/* Metrics Grid */}
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 my-2">
        {metrics.map((m, idx) => (
          <div
            key={idx}
            className="p-3 rounded-lg bg-zinc-50/70 /50 border border-zinc-200/60 dark:border-zinc-800/80 flex flex-col justify-between"
          >
            <span className="text-[11px] font-medium text-zinc-500 dark:text-zinc-400 truncate">
              {m.label}
            </span>
            <span
              className={cn(
                "text-xl font-bold mt-1 tracking-tight leading-none",
                m.tone === "success" && "text-emerald-600 ",
                m.tone === "warning" && "text-amber-600 dark:text-amber-400",
                m.tone === "error" && "text-rose-600 ",
                (!m.tone || m.tone === "default") && "text-zinc-900 dark:text-zinc-100"
              )}
            >
              {m.value}
            </span>
          </div>
        ))}
      </div>

      {/* Footer / Actions */}
      <div className="pt-3 border-t border-zinc-100 dark:border-zinc-800 flex items-center justify-between gap-2 text-xs">
        <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate">
          {footerText}
        </span>

        <div className="flex items-center gap-2 shrink-0">
          {action}

          {logsUrl && (
            <Link
              to={logsUrl}
              className="text-xs font-medium text-zinc-600 dark:text-zinc-400 hover:text-zinc-900 dark:hover:text-zinc-100 no-underline px-2 py-1 rounded hover:bg-zinc-100 dark:hover:bg-zinc-900 transition-colors"
            >
              Logs
            </Link>
          )}

          {monitorUrl && (
            <Link
              to={monitorUrl}
              className="text-xs font-medium text-zinc-900 dark:text-zinc-100 hover:underline no-underline flex items-center gap-0.5"
            >
              <span>Monitor</span>
              <ArrowUpRight className="w-3.5 h-3.5 text-zinc-400" />
            </Link>
          )}
        </div>
      </div>
    </div>
  );
}

// Alias de retrocompatibilidad
export const ServiceHealthCard = ServiceStatusCard;
export default ServiceStatusCard;
