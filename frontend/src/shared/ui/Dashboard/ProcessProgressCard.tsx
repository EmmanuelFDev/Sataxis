import React, { type ReactNode } from "react";
import { Link } from "react-router-dom";
import { ArrowUpRight, CheckCircle2, Clock } from "lucide-react";
import { cn } from "@/lib/utils";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";
import { DashboardSectionHeader } from "./DashboardSectionHeader";
import { DashboardSectionAction } from "./DashboardSectionAction";

export interface ProcessProgressItem {
  id: string | number;
  title: string;
  subtitle?: string;
  badge?: ReactNode;
  progress: number;
  total?: number;
  completed?: number;
  to?: string;
  state?: unknown;
  onClick?: () => void;
}

export interface ProcessProgressCardProps {
  /** Título de la sección */
  title: string;
  /** Metadato breve junto al título */
  meta?: ReactNode;
  /** Subtítulo descriptivo */
  description?: string;
  /** Etiqueta de la acción del header */
  actionLabel?: string;
  /** Enlace del header */
  to?: string;
  /** Objeto de estado para React Router */
  toState?: unknown;
  /** Lista de procesos/campañas */
  items: ProcessProgressItem[];
  /** Título cuando está vacío */
  emptyTitle?: string;
  /** Texto cuando está vacío */
  emptyText?: string;
  /** Acción contextual mostrada debajo del estado vacío */
  emptyAction?: ReactNode;
  /** Badge en el header */
  badge?: ReactNode;
  /** Acciones secundarias del encabezado */
  actions?: ReactNode;
  /** Altura máxima que activa virtualización */
  maxHeight?: string;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  /** Renderizador personalizado */
  renderItem?: (item: ProcessProgressItem) => ReactNode;
  className?: string;
}

/**
 * ProcessProgressCard: Lista abierta de procesos/tareas con soporte para VirtualizedList y scroll infinito.
 */
export function ProcessProgressCard({
  title,
  meta,
  description,
  actionLabel = "Ver todas",
  to,
  toState,
  items,
  emptyTitle = "Sin procesos activos",
  emptyText = "Las ejecuciones en curso y programadas aparecerán acá con su avance en tiempo real.",
  emptyAction,
  badge,
  actions,
  maxHeight,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  renderItem,
  className,
}: ProcessProgressCardProps) {
  const isVirtualized = Boolean(maxHeight || hasNextPage);

  const emptyState = (
    <div className="py-10 min-h-[160px] flex-1 flex flex-col items-center justify-center text-center gap-2.5">
      <Clock className="w-6 h-6 text-zinc-400 opacity-60 shrink-0" />
      <div className="flex flex-col items-center gap-1 max-w-[320px]">
        <span className="text-xs font-semibold text-primary-color">
          {emptyTitle}
        </span>
        <p className="text-xs text-secondary-color max-w-[280px] m-0 leading-relaxed">
          {emptyText}
        </p>
      </div>
      {emptyAction && <div className="mt-1">{emptyAction}</div>}
    </div>
  );

  const renderSingleProcess = (item: ProcessProgressItem) => {
    if (renderItem) {
      return <React.Fragment key={item.id}>{renderItem(item)}</React.Fragment>;
    }

    const clampedProgress = Math.min(100, Math.max(0, item.progress));
    const isDone = clampedProgress >= 100;

    const row = (
      <div
        className={cn(
          "py-3 flex flex-col gap-2 border-b border-zinc-200/60 dark:border-zinc-800/60 last:border-0 transition-colors",
          (item.to || item.onClick) && "cursor-pointer group/item"
        )}
        onClick={item.onClick}
      >
        {/* Row Header: Title + Badge + Percentage */}
        <div className="flex items-center justify-between gap-2">
          <div className="flex items-center gap-2 min-w-0">
            <span className="font-semibold text-xs text-zinc-900 dark:text-zinc-100 group-hover/item:text-blue-600 dark:group-hover/item:text-blue-400 transition-colors truncate">
              {item.title}
            </span>
            {item.badge}
            {item.subtitle && !item.badge && (
              <span className="text-[10px] font-medium px-2 py-0.5 rounded-full bg-zinc-100 text-zinc-700  dark:text-zinc-300 shrink-0">
                {item.subtitle}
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
        <div className="w-full h-1.5 rounded-full bg-zinc-100  overflow-hidden">
          <div
            style={{ width: `${clampedProgress}%` }}
            className={cn(
              "h-full rounded-full transition-all duration-500",
              isDone ? "bg-emerald-500" : "bg-zinc-900 dark:bg-zinc-100"
            )}
          />
        </div>

        {/* Subtitle / Counter */}
        {item.total !== undefined && (
          <div className="flex items-center justify-between text-[11px] text-zinc-400 dark:text-zinc-500">
            <span>
              {item.completed ?? 0} de {item.total} completados
            </span>
            <span>{clampedProgress < 100 ? "En proceso" : "Completado"}</span>
          </div>
        )}
      </div>
    );

    if (item.to) {
      return (
        <Link key={item.id} to={item.to} state={item.state} className="block no-underline text-inherit">
          {row}
        </Link>
      );
    }

    return <React.Fragment key={item.id}>{row}</React.Fragment>;
  };

  return (
    <div className={cn("flex flex-col select-none", className)}>
      <DashboardSectionHeader
        title={title}
        meta={meta}
        description={description}
        actions={
          <>
            {badge}
            {actions}
            {to && (
              <DashboardSectionAction
                to={to}
                state={toState}
                endIcon={<ArrowUpRight className="h-3.5 w-3.5 text-zinc-400" />}
              >
                {actionLabel}
              </DashboardSectionAction>
            )}
          </>
        }
      />

      {/* Rows: Virtualized or Direct List */}
      {isVirtualized ? (
        <VirtualizedList
          items={items}
          estimateSize={72}
          gap={0}
          maxHeight={maxHeight}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          isLoading={isLoading}
          getItemKey={(it) => it.id}
          renderItem={(it) => renderSingleProcess(it)}
          emptyElement={emptyState}
        />
      ) : (
        <div className={cn("flex flex-col divide-y divide-zinc-200/60 dark:divide-zinc-800/60", items.length === 0 && "flex-1 justify-center")}>
          {items.map((item) => renderSingleProcess(item))}

          {items.length === 0 && emptyState}
        </div>
      )}
    </div>
  );
}

export const CampaignProgressCard = ProcessProgressCard;
export default ProcessProgressCard;
