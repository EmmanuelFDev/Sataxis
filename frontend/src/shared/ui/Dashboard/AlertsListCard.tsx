import React, { type ReactNode } from "react";
import { Link } from "react-router-dom";
import { ArrowUpRight } from "lucide-react";
import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";

export interface AlertListItem {
  id?: string | number;
  title: string;
  count: number | string;
  description?: string;
  severity?: "critical" | "warning" | "info" | "neutral";
  severityLabel?: string;
  icon?: ReactNode;
  to?: string;
  onClick?: () => void;
}

export interface AlertsListCardProps {
  title: string;
  description?: string;
  items: AlertListItem[];
  emptyText?: string;
  rightBadge?: ReactNode;
  /** Altura máxima que activa virtualización con scroll infinito */
  maxHeight?: string;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  className?: string;
}

const SEVERITY_TONES: Record<string, string> = {
  critical: "rose",
  warning: "amber",
  info: "blue",
  neutral: "slate",
};

/**
 * AlertsListCard: Componente agnóstico para visualización de alertas con soporte para VirtualizedList y scroll infinito.
 */
export function AlertsListCard({
  title,
  description,
  items,
  emptyText = "Sin alertas registradas",
  rightBadge,
  maxHeight,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  className,
}: AlertsListCardProps) {
  const isVirtualized = Boolean(maxHeight || hasNextPage);

  const renderSingleAlert = (item: AlertListItem, idx: number) => {
    const sev = item.severity ?? "warning";
    const tone = SEVERITY_TONES[sev] ?? "neutral";

    const row = (
      <div
        className={cn(
          "group flex items-center justify-between gap-3 py-2.5 border-b border-zinc-200/60 dark:border-zinc-800/60 last:border-0 transition-colors",
          (item.to || item.onClick) &&
          "cursor-pointer hover:bg-zinc-50/50 dark:hover:bg-zinc-900/30 rounded-lg px-2 -mx-2"
        )}
        onClick={item.onClick}
      >
        {/* Left: Icon + Title + Count + Description */}
        <div className="flex items-center gap-3 min-w-0">
          {item.icon && (
            <div className="shrink-0 text-zinc-600 dark:text-zinc-400 [&_svg]:size-4">
              {item.icon}
            </div>
          )}

          <div className="flex flex-col min-w-0">
            <div className="flex items-center gap-2">
              <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 group-hover:text-blue-600 dark:group-hover:text-blue-400 transition-colors truncate">
                {item.title}
              </span>
              <span className="text-[10px] font-bold text-zinc-900 dark:text-zinc-100 bg-zinc-100  px-1.5 py-0.2 rounded-full">
                {item.count}
              </span>
            </div>
            {item.description && (
              <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5">
                {item.description}
              </span>
            )}
          </div>
        </div>

        {/* Right: Severity Tag + Arrow */}
        <div className="flex items-center gap-2 shrink-0">
          {item.severityLabel && (
            <Pill showIcon glowColor={tone}>
              {item.severityLabel}
            </Pill>
          )}
          {item.to && (
            <ArrowUpRight className="w-3.5 h-3.5 text-zinc-400 opacity-0 group-hover:opacity-100 group-hover:translate-x-0.5 group-hover:-translate-y-0.5 transition-all" />
          )}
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
  };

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

        {rightBadge}
      </div>

      {/* Rows: Virtualized or Direct List */}
      {isVirtualized ? (
        <VirtualizedList
          items={items}
          estimateSize={52}
          gap={0}
          maxHeight={maxHeight}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          isLoading={isLoading}
          getItemKey={(it, idx) => it.id ?? idx}
          renderItem={(it, idx) => renderSingleAlert(it, idx)}
          emptyElement={
            <div className="py-4 text-center text-xs text-zinc-400 dark:text-zinc-500">
              {emptyText}
            </div>
          }
        />
      ) : (
        <div className="flex flex-col divide-y divide-zinc-200/60 dark:divide-zinc-800/60">
          {items.map((item, idx) => renderSingleAlert(item, idx))}

          {items.length === 0 && (
            <div className="py-4 text-center text-xs text-zinc-400 dark:text-zinc-500">
              {emptyText}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

export default AlertsListCard;
