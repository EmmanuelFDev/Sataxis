import React, { type ReactNode } from "react";
import { Link } from "react-router-dom";
import { ArrowUpRight, ShieldAlert } from "lucide-react";
import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";

export interface AccountHygieneItem {
  id?: string;
  title: string;
  count: number;
  description: string;
  severity: "critical" | "warning" | "info";
  icon?: ReactNode;
  to?: string;
  onClick?: () => void;
}

export interface AccountHygieneAlertsCardProps {
  title?: string;
  description?: string;
  items: AccountHygieneItem[];
  className?: string;
}

const SEVERITY_CONFIG = {
  critical: {
    tone: "rose" as const,
    label: "Crítico",
    iconColor: "text-rose-600 ",
    dotColor: "bg-rose-500",
  },
  warning: {
    tone: "amber" as const,
    label: "Atención",
    iconColor: "text-amber-600 dark:text-amber-400",
    dotColor: "bg-amber-500",
  },
  info: {
    tone: "blue" as const,
    label: "Info",
    iconColor: "text-blue-600 dark:text-blue-400",
    dotColor: "bg-blue-500",
  },
};

/**
 * AccountHygieneAlertsCard: Panel abierto de salud y anomalías de cuentas e identidades (Cuentas huérfanas, privilegios, sin supervisor).
 * Separación limpia por border-b con accesos directos a resolución.
 */
export function AccountHygieneAlertsCard({
  title = "Cuentas & Seguridad",
  description = "Anomalías detectadas en catálogos y plataformas conectadas",
  items,
  className,
}: AccountHygieneAlertsCardProps) {
  const totalAnomalies = items.reduce((acc, it) => acc + (it.count || 0), 0);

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

        {totalAnomalies > 0 ? (
          <Pill showIcon glowColor="rose">
            {totalAnomalies} alertas
          </Pill>
        ) : (
          <Pill showIcon glowColor="emerald">
            100% consistente
          </Pill>
        )}
      </div>

      {/* Rows separated by border-b */}
      <div className="flex flex-col divide-y divide-zinc-200/60 dark:divide-zinc-800/60">
        {items.map((item, idx) => {
          const cfg = SEVERITY_CONFIG[item.severity ?? "warning"];

          const row = (
            <div
              className={cn(
                "group flex items-center justify-between gap-3 py-2.5 transition-colors",
                (item.to || item.onClick) && "cursor-pointer hover:bg-zinc-50/50 dark:hover:bg-zinc-900/30 rounded-lg px-2 -mx-2"
              )}
              onClick={item.onClick}
            >
              {/* Left: Icon + Title + Description */}
              <div className="flex items-center gap-3 min-w-0">
                <div className={cn("shrink-0", cfg.iconColor)}>
                  {item.icon ?? <ShieldAlert className="w-4 h-4" />}
                </div>

                <div className="flex flex-col min-w-0">
                  <div className="flex items-center gap-2">
                    <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 group-hover:text-blue-600 dark:group-hover:text-blue-400 transition-colors truncate">
                      {item.title}
                    </span>
                    <span className="text-[10px] font-bold text-zinc-900 dark:text-zinc-100 bg-zinc-100  px-1.5 py-0.2 rounded-full">
                      {item.count}
                    </span>
                  </div>
                  <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5">
                    {item.description}
                  </span>
                </div>
              </div>

              {/* Right: Badge + Arrow */}
              <div className="flex items-center gap-2 shrink-0">
                <Pill showIcon glowColor={cfg.tone}>
                  {cfg.label}
                </Pill>
                <ArrowUpRight className="w-3.5 h-3.5 text-zinc-400 opacity-0 group-hover:opacity-100 group-hover:translate-x-0.5 group-hover:-translate-y-0.5 transition-all" />
              </div>
            </div>
          );

          if (item.to) {
            return (
              <Link key={item.id ?? idx} to={item.to} className="no-underline text-inherit block">
                {row}
              </Link>
            );
          }

          return <React.Fragment key={item.id ?? idx}>{row}</React.Fragment>;
        })}
      </div>
    </div>
  );
}

export default AccountHygieneAlertsCard;
