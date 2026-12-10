import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";
import React, { type ReactNode } from "react";
import { Link } from "react-router-dom";

export interface StatusMatrixItem {
  id: string | number;
  title: string;
  subtitle?: string;
  info?: string;
  icon?: ReactNode;
  tag?: string;
  tagTone?: string;
  status: "success" | "warning" | "error" | "neutral";
  statusLabel?: string;
  to?: string;
  onClick?: () => void;
}

export interface StatusMatrixListCardProps {
  title: string;
  description?: string;
  headerAction?: ReactNode;
  items: StatusMatrixItem[];
  emptyText?: string;
  /** Altura máxima que activa virtualización */
  maxHeight?: string;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  className?: string;
}

const STATUS_CONFIG = {
  success: {
    container: "bg-emerald-50 text-emerald-700 border-emerald-200/70 dark:bg-emerald-950/40 ",
    dot: "bg-emerald-500",
    defaultLabel: "OK",
  },
  warning: {
    container: "bg-amber-50 text-amber-700 border-amber-200/70 dark:bg-amber-950/40 dark:text-amber-400",
    dot: "bg-amber-500",
    defaultLabel: "Aviso",
  },
  error: {
    container: "bg-rose-50 text-rose-700 border-rose-200/70 dark:bg-rose-950/40 ",
    dot: "bg-rose-500",
    defaultLabel: "Error",
  },
  neutral: {
    container: "bg-zinc-100 text-zinc-700 border-zinc-200/70  dark:text-zinc-300",
    dot: "bg-zinc-400",
    defaultLabel: "Inactivo",
  },
};

/**
 * StatusMatrixListCard: Matriz de estado de conexiones o servicios con soporte para VirtualizedList y scroll infinito.
 */
export function StatusMatrixListCard({
  title,
  description,
  headerAction,
  items,
  emptyText = "Sin registros",
  maxHeight,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  className,
}: StatusMatrixListCardProps) {
  const isVirtualized = Boolean(maxHeight || hasNextPage);

  const renderSingleRow = (it: StatusMatrixItem) => {
    const cfg = STATUS_CONFIG[it.status ?? "neutral"];

    const row = (
      <div
        onClick={it.onClick}
        className={cn(
          "flex items-center justify-between gap-3 py-2.5 border-b border-zinc-200/60 dark:border-zinc-800/60 last:border-0 transition-colors group",
          (it.to || it.onClick) && "cursor-pointer"
        )}
      >
        {/* Left: Icon + Title + Subtitle + Info */}
        <div className="flex items-center gap-3 min-w-0">
          {it.icon && (
            <div className="w-7 h-7 rounded-lg bg-zinc-100  text-zinc-700 dark:text-zinc-200 flex items-center justify-center shrink-0 [&_svg]:size-3.5">
              {it.icon}
            </div>
          )}

          <div className="flex flex-col min-w-0">
            <div className="flex items-center gap-2">
              <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 truncate group-hover:text-blue-600 dark:group-hover:text-blue-400 transition-colors">
                {it.title}
              </span>
              {it.subtitle && (
                <span className="text-[10px] font-mono text-zinc-400 dark:text-zinc-500">
                  {it.subtitle}
                </span>
              )}
            </div>
            {it.info && (
              <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5">
                {it.info}
              </span>
            )}
          </div>
        </div>

        {/* Right: Tag + Status Indicator */}
        <div className="flex items-center gap-2 shrink-0">
          {it.tag && (
            <Pill
              variant="slate"
              type="bordered"
              showIcon={Boolean(it.tagTone)}
              glowColor={it.tagTone}
            >
              {it.tag}
            </Pill>
          )}

          <Pill
            type="bordered"
            showIcon
            glowColor={it.status === "success" ? "emerald" : it.status === "warning" ? "amber" : it.status === "error" ? "rose" : "slate"}
          >
            {it.statusLabel ?? cfg.defaultLabel}
          </Pill>
        </div>
      </div>
    );

    if (it.to) {
      return (
        <Link key={it.id} to={it.to} className="no-underline text-inherit block">
          {row}
        </Link>
      );
    }

    return <React.Fragment key={it.id}>{row}</React.Fragment>;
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

        {headerAction}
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
          getItemKey={(it) => it.id}
          renderItem={(it) => renderSingleRow(it)}
          emptyElement={
            <div className="py-4 text-center text-xs text-zinc-400 dark:text-zinc-500">
              {emptyText}
            </div>
          }
        />
      ) : (
        <div className="flex flex-col divide-y divide-zinc-200/60 dark:divide-zinc-800/60">
          {items.map((it) => (
            <React.Fragment key={it.id}>
              {renderSingleRow(it)}
            </React.Fragment>
          ))}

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

export default StatusMatrixListCard;
