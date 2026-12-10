import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";
import { Plus } from "lucide-react";
import React from "react";

export interface EntityRowItem {
  id: string | number;
  name: string;
  subtitle?: string;
  avatarUrl?: string;
  initials?: string;
  tag?: string;
  tagTone?: string;
  statusDot?: "online" | "idle" | "offline";
  onClick?: () => void;
}

export interface EntityRowListProps {
  title: string;
  count?: number | string;
  items: EntityRowItem[];
  onAddClick?: () => void;
  emptyText?: string;
  /** Altura máxima que activa virtualización con scroll infinito */
  maxHeight?: string;
  /** Soporte para scroll infinito (TanStack Virtual) */
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  className?: string;
}

/**
 * EntityRowList: Lista agnóstica de entidades, personas o asignados con soporte de VirtualizedList y scroll infinito.
 */
export function EntityRowList({
  title,
  count,
  items,
  onAddClick,
  emptyText = "Sin registros",
  maxHeight,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  className,
}: EntityRowListProps) {
  const isVirtualized = Boolean(maxHeight || hasNextPage);

  const renderSingleRow = (item: EntityRowItem) => (
    <div
      key={item.id}
      onClick={item.onClick}
      className={cn(
        "flex items-center justify-between py-2 border-b border-zinc-200/60 dark:border-zinc-800/60 last:border-0 transition-colors",
        item.onClick &&
        "cursor-pointer hover:bg-zinc-50/50 dark:hover:bg-zinc-900/40 rounded-lg px-1.5 -mx-1.5"
      )}
    >
      {/* Avatar + Name + Subtitle */}
      <div className="flex items-center gap-2.5 min-w-0">
        <div className="relative shrink-0">
          {item.avatarUrl ? (
            <img
              src={item.avatarUrl}
              alt={item.name}
              className="w-7 h-7 rounded-full object-cover ring-1 ring-zinc-200/80 dark:ring-zinc-800"
            />
          ) : (
            <div className="w-7 h-7 rounded-full bg-zinc-200 dark:bg-zinc-700 text-zinc-700 dark:text-zinc-200 flex items-center justify-center text-[10px] font-semibold">
              {item.initials ?? item.name.slice(0, 2).toUpperCase()}
            </div>
          )}

          {item.statusDot && (
            <span
              className={cn(
                "absolute -bottom-0.5 -right-0.5 w-2 h-2 rounded-full ring-2 ring-white dark:ring-zinc-950",
                item.statusDot === "online" && "bg-emerald-500",
                item.statusDot === "idle" && "bg-amber-500",
                item.statusDot === "offline" && "bg-zinc-300"
              )}
            />
          )}
        </div>

        <div className="flex flex-col min-w-0">
          <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 truncate leading-tight">
            {item.name}
          </span>
          {item.subtitle && (
            <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5">
              {item.subtitle}
            </span>
          )}
        </div>
      </div>

      {/* Tag Pill */}
      {item.tag && (
        <Pill
          variant="slate"
          type="bordered"
          showIcon={Boolean(item.tagTone)}
          glowColor={item.tagTone}
        >
          {item.tag}
        </Pill>
      )}
    </div>
  );

  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className="flex items-center justify-between pb-2 mb-2 border-b border-zinc-200/80 dark:border-zinc-800 text-xs">
        <div className="flex items-center gap-1.5">
          <span className="font-semibold text-zinc-900 dark:text-zinc-100">
            {title}
          </span>
          {count !== undefined && (
            <span className="text-zinc-400 dark:text-zinc-500 font-normal">
              {count}
            </span>
          )}
        </div>

        <div className="flex items-center gap-1 text-zinc-400 dark:text-zinc-500">
          {onAddClick && (
            <button
              type="button"
              onClick={onAddClick}
              className="p-1 hover:text-zinc-900 dark:hover:text-zinc-100 rounded transition-colors cursor-pointer"
              title="Agregar"
            >
              <Plus className="w-3.5 h-3.5" />
            </button>
          )}
        </div>
      </div>

      {/* Rows: Virtualized or Direct list */}
      {isVirtualized ? (
        <VirtualizedList
          items={items}
          estimateSize={42}
          gap={0}
          maxHeight={maxHeight}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          isLoading={isLoading}
          getItemKey={(it) => it.id}
          renderItem={(it) => renderSingleRow(it)}
          emptyElement={
            <div className="py-3 text-center text-xs text-zinc-400 dark:text-zinc-500">
              {emptyText}
            </div>
          }
        />
      ) : (
        <div className="flex flex-col divide-y divide-zinc-200/60 dark:divide-zinc-800/60">
          {items.map((item) => (
            <React.Fragment key={item.id}>
              {renderSingleRow(item)}
            </React.Fragment>
          ))}

          {items.length === 0 && (
            <div className="py-3 text-center text-xs text-zinc-400 dark:text-zinc-500">
              {emptyText}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

export const MemberRowList = EntityRowList;
export default EntityRowList;
