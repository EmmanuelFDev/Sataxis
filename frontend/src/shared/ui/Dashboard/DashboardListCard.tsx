import { Drawer, DrawerContent } from "@/components/ui/drawer";
import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { Subtitle, Title } from "@/shared/ui/Typography";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";
import { normalizeSearchText } from "@/shared/utils/textSearch";
import { Search, X } from "lucide-react";
import { useMemo, useState, type ReactNode } from "react";
import { DashboardListItem, type DashboardListItemProps } from "./DashboardListItem";
import { DashboardSectionAction } from "./DashboardSectionAction";
import { DashboardSectionHeader } from "./DashboardSectionHeader";

export interface DashboardListCardProps<T = DashboardListItemProps> {
  /** Título principal de la sección */
  title: ReactNode;
  /** Subtítulo o descripción secundaria opcional */
  subtitle?: ReactNode;
  /** Conteo numérico o badge opcional en el header */
  count?: number | string;
  /** Acciones al costado del título */
  actions?: ReactNode;
  /** Lista de elementos */
  items: T[];
  /** Límite de elementos a mostrar en el panel inicial (ej. 5) */
  limit?: number;
  /** Habilitar acordeón expandible/colapsable con flechita (por defecto false) */
  collapsible?: boolean;
  /** Estado inicial del acordeón (por defecto true) */
  defaultExpanded?: boolean;
  /** Habilitar Drawer lateral para "Ver listado" (por defecto false, opt-in) */
  enableDrawer?: boolean;
  /** Texto del botón para ver listado completo en el Drawer (por defecto "Ver listado") */
  seeAllText?: string;
  /** Título personalizado para el Drawer */
  drawerTitle?: ReactNode;
  /** Subtítulo personalizado para el Drawer */
  drawerSubtitle?: ReactNode;
  /** Footer personalizado para el Drawer (ej. botón de acción final) */
  drawerFooter?: ReactNode;
  /** Función de búsqueda tipada sobre cada elemento */
  getSearchText?: (item: T) => string;
  /** Renderizador personalizado opcional de cada fila */
  renderItem?: (item: T, index: number, isScrolling: boolean) => ReactNode;
  /** Extractor de clave única */
  getItemKey?: (item: T, index: number) => string | number;
  /** Altura estimada de cada fila en píxeles (por defecto 44) */
  estimateSize?: number;
  /** Altura máxima que activa virtualización */
  maxHeight?: string;
  /** Soporte de scroll infinito */
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<unknown>;
  isLoading?: boolean;
  /** Elemento o mensaje cuando la lista está vacía */
  emptyText?: string;
  emptyElement?: ReactNode;
  className?: string;
}

/**
 * DashboardListCard: Componente agnóstico unificado para listados ejecutivos.
 * Drawer opt-in (enableDrawer), sin 'any', búsqueda tipada y respeto de límites.
 */
export function DashboardListCard<T = DashboardListItemProps>({
  title,
  subtitle,
  count,
  actions,
  items,
  limit,
  collapsible = false,
  defaultExpanded = true,
  enableDrawer = false,
  seeAllText = "Ver listado",
  drawerTitle,
  drawerSubtitle,
  drawerFooter,
  getSearchText,
  renderItem,
  getItemKey,
  estimateSize = 44,
  maxHeight,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  emptyText = "Sin registros",
  emptyElement,
  className,
}: DashboardListCardProps<T>) {
  const [isExpanded, setIsExpanded] = useState(defaultExpanded);
  const [isDrawerOpen, setIsDrawerOpen] = useState(false);
  const [searchQuery, setSearchQuery] = useState("");

  const visibleItems = useMemo(() => {
    if (typeof limit === "number" && limit > 0) {
      return items.slice(0, limit);
    }
    return items;
  }, [items, limit]);

  const authoritativeCount = typeof count === "number" ? count : items.length;

  // El total puede ser mayor que la muestra recibida del backend. En ese caso el
  // Drawer sigue siendo descubrible y su footer conduce al módulo completo.
  const showSeeAll = Boolean(
    enableDrawer &&
    typeof limit === "number" &&
    (items.length > limit || authoritativeCount > items.length)
  );

  // Filtrado tipado para el Drawer sin `any`
  const filteredDrawerItems = useMemo(() => {
    if (!searchQuery.trim()) return items;
    const q = normalizeSearchText(searchQuery);

    return items.filter((item) => {
      if (getSearchText) {
        return normalizeSearchText(getSearchText(item)).includes(q);
      }
      const record = item as Record<string, unknown>;
      const titleStr = normalizeSearchText(record.title);
      const subtitleStr = normalizeSearchText(record.subtitle);
      return titleStr.includes(q) || subtitleStr.includes(q);
    });
  }, [items, searchQuery, getSearchText]);

  const isVirtualized = Boolean(maxHeight || hasNextPage);

  const defaultRenderItem = (item: T, index: number) => {
    const itemProps = item as unknown as DashboardListItemProps;
    return <DashboardListItem key={itemProps.id ?? index} {...itemProps} />;
  };

  const actualRenderItem = renderItem ?? defaultRenderItem;

  const resolvedEmptyElement = emptyElement ?? (
    <div className="py-8 flex-1 flex flex-col items-center justify-center text-center text-xs text-secondary-color">
      {emptyText}
    </div>
  );

  return (
    <div className={cn("flex flex-col", className)}>
      <DashboardSectionHeader
        title={title}
        description={subtitle}
        collapsible={collapsible}
        expanded={isExpanded}
        onToggle={() => setIsExpanded((prev) => !prev)}
        meta={
          count !== undefined ? (
            <span className="rounded-full bg-zinc-100 px-2 py-0.5 text-xs font-semibold text-secondary-color ">
              {count}
            </span>
          ) : undefined
        }
        actions={
          <>
            {actions}
            {showSeeAll && (
              <DashboardSectionAction
                onClick={() => setIsDrawerOpen(true)}
              >
                {seeAllText}
              </DashboardSectionAction>
            )}
          </>
        }
      />

      {/* Cuerpo de la lista en el dashboard */}
      {isExpanded && (
        isVirtualized ? (
          <VirtualizedList<T>
            items={visibleItems}
            estimateSize={estimateSize}
            gap={2}
            maxHeight={maxHeight}
            hasNextPage={hasNextPage}
            isFetchingNextPage={isFetchingNextPage}
            fetchNextPage={fetchNextPage}
            isLoading={isLoading}
            getItemKey={getItemKey ?? ((it, idx) => (it as Record<string, unknown>)?.id as string ?? idx)}
            renderItem={actualRenderItem}
            emptyElement={resolvedEmptyElement}
          />
        ) : (
          <div className={cn("flex flex-col gap-0.5 animate-in fade-in duration-150", visibleItems.length === 0 && "flex-1 justify-center")}>
            {visibleItems.map((item, idx) => actualRenderItem(item, idx, false))}
            {visibleItems.length === 0 && resolvedEmptyElement}
          </div>
        )
      )}

      {/* Drawer lateral deslizable cuando enableDrawer está activo */}
      {enableDrawer && (
        <Drawer
          open={isDrawerOpen}
          onOpenChange={(isOpen) => {
            setIsDrawerOpen(isOpen);
            if (!isOpen) setSearchQuery("");
          }}
          swipeDirection="right"
        >
          <DrawerContent
            style={{ width: "38rem", maxWidth: "92vw" }}
            className="border border-soft rounded-2xl m-2 bg-white  shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
          >
            {/* Header del Drawer */}
            <div className="flex items-center justify-between px-5 py-4 border-b border-soft">
              <div className="flex flex-col min-w-0">
                <div className="flex items-center gap-2">
                  <Title size="lg">{drawerTitle ?? title}</Title>
                  {count !== undefined && (
                    <Pill variant="slate" size="xs" type="bordered">
                      {count}
                    </Pill>
                  )}
                </div>
                {(drawerSubtitle ?? subtitle) && (
                  <Subtitle size="xs" className="mt-0.5">
                    {drawerSubtitle ?? subtitle}
                  </Subtitle>
                )}
              </div>
              <button
                type="button"
                onClick={() => setIsDrawerOpen(false)}
                className="p-1.5 rounded-lg text-secondary-color hover:text-primary-color hover:bg-zinc-100 dark:hover:bg-zinc-800 transition-colors cursor-pointer"
                aria-label="Cerrar"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            {/* Buscador dentro del Drawer si hay más de 3 items */}
            {items.length > 3 && (
              <div className="px-4 py-2.5 border-b border-soft bg-zinc-50/50 /50">
                <div className="relative flex items-center">
                  <Search className="w-3.5 h-3.5 absolute left-2.5 text-zinc-400 pointer-events-none" />
                  <input
                    type="text"
                    placeholder="Buscar en el listado recibido..."
                    value={searchQuery}
                    onChange={(e) => setSearchQuery(e.target.value)}
                    className="w-full pl-8 pr-3 py-1 text-xs bg-transparent rounded-md border border-soft text-primary-color placeholder:text-zinc-400 focus:outline-none focus:border-zinc-400 dark:focus:border-zinc-600 transition-colors"
                  />
                </div>
              </div>
            )}

            {/* Lista completa scrollable dentro del Drawer */}
            <div className="flex-1 min-h-0 p-3 overflow-y-auto sataxis-custom-scrollbar flex flex-col gap-0.5">
              {filteredDrawerItems.map((item, idx) => actualRenderItem(item, idx, false))}
              {filteredDrawerItems.length === 0 && (
                <div className="py-12 text-center text-xs text-zinc-400 dark:text-zinc-500">
                  {searchQuery ? "No se encontraron elementos para la búsqueda" : emptyText}
                </div>
              )}
            </div>

            {/* Footer opcional del Drawer (ej. botón acción hacia el módulo) */}
            {drawerFooter && (
              <div className="px-5 py-3 border-t border-soft bg-zinc-50/50 /50 flex justify-end">
                {drawerFooter}
              </div>
            )}
          </DrawerContent>
        </Drawer>
      )}
    </div>
  );
}

export default DashboardListCard;
