import { cn } from "@/lib/utils";
import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";

export type SlidingNavTone = "blue" | "emerald" | "purple" | "amber" | "rose" | "zinc";

export interface SlidingNavItem {
  id: string;
  label: ReactNode;
  subtitle?: ReactNode;
  icon?: ReactNode;
  badge?: ReactNode;
  meta?: ReactNode;
  disabled?: boolean;
}

export interface SlidingNavListProps {
  /** Título superior de la lista */
  title?: ReactNode;
  /** Subtítulo o descripción secundaria */
  subtitle?: ReactNode;
  /** Lista de elementos navegables */
  items: SlidingNavItem[];
  /** ID del ítem seleccionado (modo controlado) */
  selectedId?: string;
  /** ID inicial por defecto (modo no controlado) */
  defaultSelectedId?: string;
  /** Callback al seleccionar un ítem */
  onSelect?: (id: string, item: SlidingNavItem) => void;
  /** Tono de color del indicador flotante */
  indicatorTone?: SlidingNavTone;
  /** Posición del riel indicador ('left' o 'right') */
  indicatorPosition?: "left" | "right";
  /** Tamaño de espaciado y tipografía */
  size?: "sm" | "md" | "lg";
  /** Slot de acción superior derecha en el header */
  action?: ReactNode;
  className?: string;
}

const TONE_CLASSES: Record<SlidingNavTone, string> = {
  blue: "bg-blue-600 dark:bg-blue-500 shadow-blue-500/20",
  emerald: "bg-emerald-600 dark:bg-emerald-500 shadow-emerald-500/20",
  purple: "bg-purple-600 dark:bg-purple-500 shadow-purple-500/20",
  amber: "bg-amber-500 dark:bg-amber-400 shadow-amber-500/20",
  rose: "bg-rose-600 dark:bg-rose-500 shadow-rose-500/20",
  zinc: "bg-zinc-800 dark:bg-zinc-200 shadow-zinc-500/20",
};

const ICON_TONE_CLASSES: Record<SlidingNavTone, string> = {
  blue: "text-blue-600 dark:text-blue-400",
  emerald: "text-emerald-600 ",
  purple: "text-purple-600 dark:text-purple-400",
  amber: "text-amber-500 dark:text-amber-400",
  rose: "text-rose-600 ",
  zinc: "text-zinc-900 dark:text-zinc-100",
};

const SIZE_CLASSES = {
  sm: {
    item: "py-1.5 px-2.5 text-xs",
    icon: "[&_svg]:size-3.5",
    inset: 3,
  },
  md: {
    item: "py-2 px-3 text-xs",
    icon: "[&_svg]:size-4",
    inset: 4,
  },
  lg: {
    item: "py-2.5 px-3.5 text-sm",
    icon: "[&_svg]:size-4.5",
    inset: 5,
  },
};

/**
 * SlidingNavList: Lista de selección con indicador deslizante en riel lateral (Floating Active Indicator).
 * Ideal para listas de versiones/releases, navegación vertical por secciones (ScrollSpy), y pestañas laterales.
 */
export function SlidingNavList({
  title,
  subtitle,
  items,
  selectedId,
  defaultSelectedId,
  onSelect,
  indicatorTone = "blue",
  indicatorPosition = "left",
  size = "md",
  action,
  className,
}: SlidingNavListProps) {
  const [internalSelectedId, setInternalSelectedId] = useState<string>(
    defaultSelectedId ?? items[0]?.id ?? ""
  );

  const activeId = selectedId !== undefined ? selectedId : internalSelectedId;

  const [indicatorStyle, setIndicatorStyle] = useState<{
    top: number;
    height: number;
    opacity: number;
  }>({
    top: 0,
    height: 0,
    opacity: 0,
  });

  const containerRef = useRef<HTMLDivElement>(null);
  const itemsRef = useRef<Map<string, HTMLButtonElement>>(new Map());
  const sizeConfig = SIZE_CLASSES[size];

  const updateIndicator = useCallback(() => {
    const activeElement = itemsRef.current.get(activeId);
    const container = containerRef.current;

    if (activeElement && container) {
      const containerRect = container.getBoundingClientRect();
      const itemRect = activeElement.getBoundingClientRect();

      const top = itemRect.top - containerRect.top + sizeConfig.inset;
      const height = Math.max(12, itemRect.height - sizeConfig.inset * 2);

      setIndicatorStyle({
        top,
        height,
        opacity: 1,
      });
    } else {
      setIndicatorStyle((prev) => ({ ...prev, opacity: 0 }));
    }
  }, [activeId, sizeConfig.inset]);

  useEffect(() => {
    updateIndicator();
  }, [updateIndicator, items]);

  // Recalcular si cambia el tamaño de la ventana o contenedor
  useEffect(() => {
    const container = containerRef.current;
    if (!container) return;

    const resizeObserver = new ResizeObserver(() => {
      updateIndicator();
    });

    resizeObserver.observe(container);
    return () => resizeObserver.disconnect();
  }, [updateIndicator]);

  const handleItemClick = (item: SlidingNavItem) => {
    if (item.disabled) return;
    if (selectedId === undefined) {
      setInternalSelectedId(item.id);
    }
    onSelect?.(item.id, item);
  };

  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header opcional */}
      {(title || subtitle || action) && (
        <div className="flex items-center justify-between pb-2 mb-1 px-1">
          <div className="flex flex-col min-w-0">
            {title && (
              <h4 className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 m-0 truncate">
                {title}
              </h4>
            )}
            {subtitle && (
              <p className="text-[11px] text-zinc-500 dark:text-zinc-400 m-0 mt-0.5 truncate">
                {subtitle}
              </p>
            )}
          </div>
          {action && <div className="shrink-0">{action}</div>}
        </div>
      )}

      {/* Contenedor del riel con la barra animada */}
      <div ref={containerRef} className="relative flex flex-col gap-1 w-full" role="tablist">
        {/* Barra flotante indicadora */}
        <span
          className={cn(
            "absolute w-[3.5px] rounded-full transition-all duration-200 ease-[cubic-bezier(0.2,0,0,1)] pointer-events-none shadow-xs",
            indicatorPosition === "left" ? "left-0" : "right-0",
            TONE_CLASSES[indicatorTone]
          )}
          style={{
            transform: `translateY(${indicatorStyle.top}px)`,
            height: `${indicatorStyle.height}px`,
            opacity: indicatorStyle.opacity,
          }}
          aria-hidden="true"
        />

        {/* Lista de botones/ítems */}
        {items.map((item) => {
          const isSelected = item.id === activeId;

          return (
            <button
              key={item.id}
              ref={(el) => {
                if (el) itemsRef.current.set(item.id, el);
                else itemsRef.current.delete(item.id);
              }}
              type="button"
              role="tab"
              aria-selected={isSelected}
              disabled={item.disabled}
              onClick={() => handleItemClick(item)}
              className={cn(
                "group flex items-center justify-between gap-3 rounded-lg font-medium transition-all duration-150 text-left outline-none cursor-pointer",
                indicatorPosition === "left" ? "ml-2.5" : "mr-2.5",
                sizeConfig.item,
                isSelected
                  ? "bg-zinc-100/90 /80 text-zinc-900 dark:text-zinc-100 font-semibold"
                  : "text-zinc-600 dark:text-zinc-400 hover:text-zinc-900 dark:hover:text-zinc-200 hover:bg-zinc-50/80 dark:hover:bg-zinc-900/40",
                item.disabled && "opacity-40 cursor-not-allowed pointer-events-none"
              )}
            >
              {/* Left: Icon + Label + Subtitle */}
              <div className="flex items-center gap-2.5 min-w-0 flex-1">
                {item.icon && (
                  <span
                    className={cn(
                      "shrink-0 transition-colors",
                      sizeConfig.icon,
                      isSelected
                        ? ICON_TONE_CLASSES[indicatorTone]
                        : "text-zinc-400 group-hover:text-zinc-600 dark:group-hover:text-zinc-300"
                    )}
                  >
                    {item.icon}
                  </span>
                )}

                <div className="flex flex-col min-w-0 flex-1">
                  <span className="truncate leading-tight">{item.label}</span>
                  {item.subtitle && (
                    <span className="text-[10px] text-zinc-400 dark:text-zinc-500 font-normal truncate mt-0.5">
                      {item.subtitle}
                    </span>
                  )}
                </div>
              </div>

              {/* Right: Badge / Meta */}
              {(item.badge || item.meta) && (
                <div className="flex items-center gap-1.5 shrink-0">
                  {item.badge}
                  {item.meta && (
                    <span className="text-[10px] text-zinc-400 dark:text-zinc-500 font-normal">
                      {item.meta}
                    </span>
                  )}
                </div>
              )}
            </button>
          );
        })}
      </div>
    </div>
  );
}

export default SlidingNavList;
