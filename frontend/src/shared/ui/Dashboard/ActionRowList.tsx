import React, { type ReactNode } from "react";
import { Link } from "react-router-dom";
import { cn } from "@/lib/utils";

export interface ActionRowItem {
  id?: string | number;
  title: string;
  description?: string;
  icon?: ReactNode;
  badge?: ReactNode;
  action?: ReactNode;
  to?: string;
  onClick?: () => void;
}

export interface ActionRowListProps {
  /** Título de la sección */
  title?: string;
  /** Subtítulo o badge */
  headerRight?: ReactNode;
  /** Lista de filas de acción / integración */
  items: ActionRowItem[];
  /** Disposición en 1 columna o 2 columnas (grid) */
  columns?: 1 | 2;
  /** Renderizador personalizado opcional */
  renderItem?: (item: ActionRowItem) => ReactNode;
  className?: string;
}

/**
 * ActionRowList: Lista abierta de acciones, integraciones o módulos (estilo Raycast Store / Vercel Apps).
 * Sin cajas pesadas ni fondos forzados, integración fluida con iconos, títulos y botones de acción a la derecha.
 */
export function ActionRowList({
  title,
  headerRight,
  items,
  columns = 2,
  renderItem,
  className,
}: ActionRowListProps) {
  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Optional Section Header with subtle bottom line */}
      {(title || headerRight) && (
        <div className="flex items-center justify-between pb-2 mb-3 border-b border-zinc-100 dark:border-zinc-800">
          {title && (
            <h4 className="text-xs font-semibold uppercase tracking-wider text-zinc-500 dark:text-zinc-400 m-0">
              {title}
            </h4>
          )}
          {headerRight}
        </div>
      )}

      {/* Grid or Column of Items */}
      <div
        className={cn(
          "grid gap-x-8 gap-y-3.5",
          columns === 2 ? "grid-cols-1 md:grid-cols-2" : "grid-cols-1"
        )}
      >
        {items.map((item, idx) => {
          if (renderItem) {
            return <React.Fragment key={item.id ?? idx}>{renderItem(item)}</React.Fragment>;
          }

          const row = (
            <div
              className={cn(
                "group flex items-center justify-between gap-3 py-1 transition-colors",
                (item.to || item.onClick) && "cursor-pointer"
              )}
              onClick={item.onClick}
            >
              <div className="flex items-center gap-3 min-w-0">
                {item.icon && (
                  <div className="w-8 h-8 rounded-lg flex items-center justify-center shrink-0 text-zinc-700 dark:text-zinc-200 bg-zinc-100 /80 transition-transform group-hover:scale-105">
                    {item.icon}
                  </div>
                )}
                <div className="flex flex-col min-w-0">
                  <div className="flex items-center gap-2">
                    <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 group-hover:text-blue-600 dark:group-hover:text-blue-400 transition-colors truncate">
                      {item.title}
                    </span>
                    {item.badge}
                  </div>
                  {item.description && (
                    <span className="text-[11px] text-zinc-500 dark:text-zinc-400 truncate">
                      {item.description}
                    </span>
                  )}
                </div>
              </div>

              {item.action && <div className="shrink-0">{item.action}</div>}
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

export default ActionRowList;
