import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { ArrowUpRight, Plug } from "lucide-react";
import { Link } from "react-router-dom";

export interface ConnectorSyncItem {
  id: string | number;
  name: string;
  platformType: string;
  mode: "read_only" | "active_remediation";
  lastSyncAt: string;
  status: "success" | "warning" | "error" | "syncing";
  to?: string;
  onSyncNow?: () => void;
}

export interface ConnectorSyncMatrixCardProps {
  title?: string;
  description?: string;
  items: ConnectorSyncItem[];
  className?: string;
}

/**
 * ConnectorSyncMatrixCard: Grilla abierta de conectores técnicos e integraciones con plataformas.
 * Visualiza el modo (Solo Lectura vs Remediación Automática), estado de sincronización y último latido.
 */
export function ConnectorSyncMatrixCard({
  title = "Conectores Técnicos & Plataformas",
  description = "Estado de sincronización y capacidades de remediación",
  items,
  className,
}: ConnectorSyncMatrixCardProps) {
  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className="flex items-center justify-between pb-2.5 mb-2 border-b border-zinc-200/80 dark:border-zinc-800">
        <div>
          <h3 className="text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100 m-0">
            {title}
          </h3>
          {description && (
            <p className="text-xs text-zinc-500 dark:text-zinc-400 m-0 mt-0.5">
              {description}
            </p>
          )}
        </div>

        <Link
          to="/connectors"
          className="text-xs font-medium text-zinc-500 hover:text-zinc-900 dark:hover:text-zinc-100 flex items-center gap-0.5 no-underline"
        >
          <span>Gestionar ({items.length})</span>
          <ArrowUpRight className="w-3.5 h-3.5" />
        </Link>
      </div>

      {/* Open Rows separated by border-b */}
      <div className="flex flex-col divide-y divide-zinc-200/60 dark:divide-zinc-800/60">
        {items.map((conn) => {
          const isRemediation = conn.mode === "active_remediation";
          const isError = conn.status === "error";
          const isWarning = conn.status === "warning";

          return (
            <div
              key={conn.id}
              className="flex items-center justify-between gap-3 py-2.5 transition-colors group"
            >
              {/* Left: Platform Name + Platform Type */}
              <div className="flex items-center gap-3 min-w-0">
                <div className="w-7 h-7 rounded-lg bg-zinc-100  text-zinc-700 dark:text-zinc-200 flex items-center justify-center shrink-0">
                  <Plug className="w-3.5 h-3.5" />
                </div>

                <div className="flex flex-col min-w-0">
                  <div className="flex items-center gap-2">
                    <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 truncate">
                      {conn.name}
                    </span>
                    <span className="text-[10px] font-mono text-zinc-400 dark:text-zinc-500">
                      {conn.platformType}
                    </span>
                  </div>
                  <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5">
                    Sync: {conn.lastSyncAt}
                  </span>
                </div>
              </div>

              {/* Right: Mode Badge + Status Indicator */}
              <div className="flex items-center gap-2 shrink-0">
                <Pill
                  showIcon
                  glowColor={isRemediation ? "purple" : "slate"}
                >
                  {isRemediation ? "Remediación Activa" : "Solo Lectura"}
                </Pill>

                <div
                  className={cn(
                    "flex items-center gap-1 text-[11px] font-medium px-2 py-0.5 rounded-full border",
                    conn.status === "success" &&
                    "bg-emerald-50 text-emerald-700 border-emerald-200/70 dark:bg-emerald-950/40 ",
                    isWarning &&
                    "bg-amber-50 text-amber-700 border-amber-200/70 dark:bg-amber-950/40 dark:text-amber-400",
                    isError &&
                    "bg-rose-50 text-rose-700 border-rose-200/70 dark:bg-rose-950/40 "
                  )}
                >
                  <span
                    className={cn(
                      "w-1.5 h-1.5 rounded-full shrink-0",
                      conn.status === "success" && "bg-emerald-500",
                      isWarning && "bg-amber-500",
                      isError && "bg-rose-500"
                    )}
                  />
                  <span>{conn.status === "success" ? "OK" : isWarning ? "Aviso" : "Fallo"}</span>
                </div>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}

export default ConnectorSyncMatrixCard;
