import { cn } from "@/lib/utils";
import { ArrowUpRight, CheckCircle2, Clock } from "lucide-react";
import { type ReactNode } from "react";
import { Link } from "react-router-dom";

export interface CampaignProgressItem {
  id: string | number;
  title: string;
  stage?: string;
  progress: number;
  totalItems?: number;
  completedItems?: number;
  statusTone?: "running" | "completed" | "warning";
  to?: string;
}

export interface CampaignProgressCardProps {
  title: string;
  description?: string;
  actionLabel?: string;
  to?: string;
  items: CampaignProgressItem[];
  emptyTitle?: string;
  emptyText?: string;
  badge?: ReactNode;
  className?: string;
}

export function CampaignProgressCard({
  title,
  description,
  actionLabel = "Ver todas",
  to,
  items,
  emptyTitle = "Sin campañas activas",
  emptyText = "Las ejecuciones en curso y programadas aparecerán acá con su avance en tiempo real.",
  badge,
  className,
}: CampaignProgressCardProps) {
  return (
    <div
      className={cn(
        "flex flex-col justify-between rounded-xl border border-zinc-200/80 bg-white p-5 shadow-xs transition-all dark:border-zinc-800 dark:bg-zinc-950 select-none",
        className
      )}
    >
      {/* Header */}
      <div className="flex items-start justify-between gap-2 mb-3">
        <div>
          <h3 className="text-sm font-semibold text-zinc-900 dark:text-zinc-100 m-0">
            {title}
          </h3>
          {description && (
            <p className="text-xs text-zinc-500 dark:text-zinc-400 m-0 mt-0.5">
              {description}
            </p>
          )}
        </div>

        <div className="flex items-center gap-2 shrink-0">
          {badge}
          {to && (
            <Link
              to={to}
              className="text-xs font-medium text-zinc-600 dark:text-zinc-400 hover:text-zinc-900 dark:hover:text-zinc-100 flex items-center gap-0.5 no-underline group"
            >
              <span>{actionLabel}</span>
              <ArrowUpRight className="w-3.5 h-3.5 group-hover:translate-x-0.5 group-hover:-translate-y-0.5 transition-transform text-zinc-400" />
            </Link>
          )}
        </div>
      </div>

      {/* List of campaigns */}
      <div className="flex flex-col gap-2.5">
        {items.map((item) => {
          const clampedProgress = Math.min(100, Math.max(0, item.progress));
          const isDone = clampedProgress >= 100;

          const row = (
            <div
              key={item.id}
              className="p-3 rounded-lg border border-zinc-200/60 bg-zinc-50/50 hover:bg-zinc-50 dark:border-zinc-800/80 /40 dark:hover:bg-zinc-900/70 transition-colors flex flex-col gap-2 group/item"
            >
              {/* Row Header */}
              <div className="flex items-center justify-between gap-2">
                <div className="flex items-center gap-2 min-w-0">
                  <span className="font-medium text-xs text-zinc-900 dark:text-zinc-100 truncate">
                    {item.title}
                  </span>
                  {item.stage && (
                    <span className="text-[10px] font-medium px-1.5 py-0.5 rounded bg-zinc-200/60 text-zinc-700  dark:text-zinc-300 shrink-0">
                      {item.stage}
                    </span>
                  )}
                </div>

                <div className="flex items-center gap-1.5 shrink-0 text-xs font-bold">
                  {isDone ? (
                    <span className="text-emerald-600  flex items-center gap-1">
                      <CheckCircle2 className="w-3.5 h-3.5" />
                      100%
                    </span>
                  ) : (
                    <span className="text-zinc-900 dark:text-zinc-100">
                      {clampedProgress}%
                    </span>
                  )}
                </div>
              </div>

              {/* Progress Bar */}
              <div className="w-full h-1.5 rounded-full bg-zinc-200/80  overflow-hidden">
                <div
                  style={{ width: `${clampedProgress}%` }}
                  className={cn(
                    "h-full rounded-full transition-all duration-500",
                    isDone
                      ? "bg-emerald-500"
                      : "bg-zinc-900 dark:bg-zinc-100"
                  )}
                />
              </div>

              {/* Subtitle count if available */}
              {item.totalItems !== undefined && (
                <div className="flex items-center justify-between text-[11px] text-zinc-400 dark:text-zinc-500">
                  <span>{item.completedItems ?? 0} de {item.totalItems} ítems resueltos</span>
                  <span>{clampedProgress < 100 ? "En proceso" : "Completado"}</span>
                </div>
              )}
            </div>
          );

          if (item.to) {
            return (
              <Link key={item.id} to={item.to} className="block no-underline text-inherit">
                {row}
              </Link>
            );
          }

          return row;
        })}

        {items.length === 0 && (
          <div className="py-6 flex flex-col items-center justify-center text-center p-3 rounded-lg border border-dashed border-zinc-200 dark:border-zinc-800 bg-zinc-50/40 /20">
            <Clock className="w-5 h-5 text-zinc-400 mb-1.5 opacity-60" />
            <span className="text-xs font-medium text-zinc-700 dark:text-zinc-300">
              {emptyTitle}
            </span>
            <p className="text-[11px] text-zinc-400 dark:text-zinc-500 max-w-[240px] m-0 mt-0.5">
              {emptyText}
            </p>
          </div>
        )}
      </div>
    </div>
  );
}

export default CampaignProgressCard;
