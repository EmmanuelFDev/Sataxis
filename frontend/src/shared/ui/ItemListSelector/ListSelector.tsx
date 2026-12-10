import { UiTooltip } from "@/components/tooltip/tooltip";
import { Loader } from "@/components/ui/Loaders/Loader";
import { cn } from "@/lib/utils";
import { useDebouncedSearch } from "@/shared/hooks/useDebouncedSearch";
import type {
  EntityListNavigationKind,
  EntityListNavigationTarget,
} from "@/shared/navigation/entityListNavigation";
import {
  EmptyEntityCreateLink,
  type EmptyEntityCreateAction,
} from "@/shared/navigation/EmptyEntityCreateLink";
import { CarouselOverflow } from "@/shared/ui/CarouselOverflow";
import { DashboardListItem } from "@/shared/ui/Dashboard/DashboardListItem";
import { FormLayout } from "@/shared/ui/FormLayout";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";
import { normalizeSearchText } from "@/shared/utils/textSearch";
import { useMemo, useRef, useState, type ReactNode } from "react";
import { Pagination } from "../Pagination/Pagination";
import { CategoryFilterPill } from "./CategoryFilterPill";
import {
  DEFAULT_SELECTOR_MAX_HEIGHT,
  DEFAULT_SELECTOR_MIN_HEIGHT,
} from "./heightUtils";
import { CheckboxIndicator, RadioIndicator } from "./SelectionIndicators";
import { SelectorItemRow } from "./SelectorItemRow";
import { SelectorPanel } from "./SelectorPanel";
import { SelectorSearchInput } from "./SelectorSearchInput";
import { useAdaptiveFullscreenSelectorHeight } from "./useAdaptiveFullscreenSelectorHeight";
import { useRangeSelection } from "./useRangeSelection";

const CheckIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
    <path d="M20 6 9 17l-5-5" />
  </svg>
);

const ChevronDownIcon = ({ className = "w-4 h-4" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="m6 9 6 6 6-6" />
  </svg>
);

const EmptyListIcon = ({ className = "w-6 h-6" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
    <rect width="18" height="18" x="3" y="3" rx="3" />
    <path d="M8 9h8" />
    <path d="M8 13h8" />
    <path d="M8 17h4" />
  </svg>
);

export const SelectorActionLabel = ({ children, className = "", onClick }: { children: React.ReactNode; className?: string; onClick?: () => void }) => (
  <span onClick={onClick} className={cn("text-xs text-normal text-placeholder-color hover:text-slate-700 transition-colors cursor-pointer", className)}>
    {children}
  </span>
);

export interface ListSelectorItem {
  id: string;
  name: string;
  category?: string;
  secondaryText?: string;
  badge?: string;
  badgeVariant?: "gray" | "green" | "blue" | "red" | "yellow" | "purple" | "neutral" | "primary" | "secondary" | "success" | "warning" | "danger" | "info";
  avatarUrl?: string;
  isCurrentUser?: boolean;
  activeCount?: number;
  /** Destinos de catálogo disponibles para consultar las entidades relacionadas. */
  navigationTargets?: readonly EntityListNavigationTarget[];
  /** Impide seleccionar esta opción sin deshabilitar el selector completo. */
  disabled?: boolean;
  /** En relaciones existentes, permite distinguir el bloqueo de retiro del de alta. Por defecto usa disabled. */
  removalDisabled?: boolean;
  /** Explica visualmente por qué la opción no puede seleccionarse. */
  disabledReason?: string;
  /** Estado o indicador contextual mostrado al final de la fila. */
  statusIndicator?: ReactNode;
  /** Versión compacta del indicador para el popover de elementos seleccionados. */
  compactStatusIndicator?: ReactNode;
  /** Tono semántico opcional de la fila, independiente del dominio consumidor. */
  rowTone?: 'danger' | 'pending';
}

// Alias for backward compatibility
export type ItemSelectorItem = ListSelectorItem;

export interface ListSelectorPaginationProps {
  page: number;
  pageSize: number;
  totalResults: number;
  onPageChange: (page: number) => void;
}

export type ItemListSelectorPaginationProps = ListSelectorPaginationProps;

export interface ListSelectorProps {
  label?: string;
  /** Encabezado del panel de resultados, reutiliza el patrón visual del listado dual. */
  panelLabel?: string;
  /** Total autoritativo del backend para el contador del panel. */
  panelCount?: number;
  required?: boolean;
  items: ListSelectorItem[];
  allItems?: ListSelectorItem[];
  selectedItems?: ListSelectorItem[];
  onFetchAll?: (search?: string) => Promise<ListSelectorItem[]> | ListSelectorItem[];
  selectedIds: string[];
  onSelectionChange: (ids: string[]) => void;
  categoriesList?: string[];
  groupByCategory?: boolean;
  pagination?: ListSelectorPaginationProps;
  /** Altura máxima del panel (ej. 300 o "max-h-[300px]") */
  maxHeight?: string | number;
  /** Altura mínima del panel (ej. 300 o "min-h-[300px]") */
  minHeight?: string | number;
  /** Altura fija del viewport del listado. Evita cambios de geometría entre carga, vacío y resultados. */
  height?: string | number;
  searchPlaceholder?: string;
  search?: string;
  onSearchChange?: (search: string) => void;
  className?: string;
  /** Mantiene navegación, búsqueda y consulta de seleccionados, pero bloquea cambios. */
  readOnly?: boolean;
  disabled?: boolean;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  /** Modo de búsqueda: 'debounce' (automático con delay) o 'submit' (solo al presionar Enter) */
  searchMode?: "debounce" | "submit";
  /** Delay en ms para búsqueda por debounce (por defecto 400ms) */
  searchDebounceDelay?: number;
  /** Ícono opcional personalizado para estados vacíos */
  emptyIcon?: React.ReactNode;
  /** Enlace opcional para abrir el alta de la entidad en una nueva pestaña cuando no hay elementos disponibles. */
  emptyCreateAction?: EmptyEntityCreateAction | EntityListNavigationKind;
  /** Límite opcional de selecciones (ej: 1 para selección única) */
  maxSelections?: number;
  /** Ocultar barra de acciones superior (contador de seleccionados y botón seleccionar todo) */
  hideActions?: boolean;
  /** Ocultar el radio/checkbox cuando el componente se usa como listado de solo lectura. */
  hideSelectionIndicator?: boolean;
  /** Ocultar barra de búsqueda interna */
  hideSearch?: boolean;
  /** Control rendered next to the search field, for example a server-side type filter. */
  searchEndSlot?: ReactNode;
  /** Modo visual: 'default' (panel tradicional con borde/sombra) o 'minimal' (panel transparente con DashboardListItem) */
  variant?: "default" | "minimal";
  renderSelectedItemAction?: (item: ListSelectorItem) => React.ReactNode;
  /** Acciones adicionales integradas en el menú contextual único de cada fila. */
  renderItemMenuActions?: (item: ListSelectorItem) => readonly React.ReactNode[];
  /** Mantiene esas acciones cuando el selector está en consulta; úselo sólo para acciones no mutantes. */
  allowItemMenuActionsWhenInactive?: boolean;
  /** Acciones de menú visibles sólo cuando el elemento está seleccionado. */
  renderSelectedItemMenuActions?: (item: ListSelectorItem) => readonly React.ReactNode[];
  /** Si la búsqueda y paginación son delegadas al servidor */
  remoteSearch?: boolean;
  /** Error opcional para mostrar en el panel */
  error?: string | boolean | Error | null;
  /** Renderizador opcional de tooltip contextual para cada ítem */
  renderItemTooltip?: (item: ListSelectorItem) => React.ReactNode | null;
  /** Delay en ms antes de mostrar el tooltip (por defecto 300ms) */
  tooltipDelay?: number;
}


export type ItemListSelectorProps = ListSelectorProps;

export function ListSelector({
  label,
  panelLabel,
  panelCount,
  required = false,
  items,
  allItems,
  selectedItems,
  onFetchAll,
  selectedIds,
  onSelectionChange,
  categoriesList,
  groupByCategory = false,
  pagination,
  maxHeight = DEFAULT_SELECTOR_MAX_HEIGHT,
  minHeight = DEFAULT_SELECTOR_MIN_HEIGHT,
  height,
  searchPlaceholder = "Buscar...",
  search: controlledSearch,
  onSearchChange,
  className = "",
  readOnly = false,
  disabled = false,
  hasNextPage,
  isFetchingNextPage,
  fetchNextPage,
  isLoading,
  searchMode = "debounce",
  searchDebounceDelay = 400,
  emptyIcon,
  emptyCreateAction,
  maxSelections,
  hideActions = false,
  hideSelectionIndicator = false,
  hideSearch = false,
  searchEndSlot,
  variant = "default",
  renderSelectedItemAction,
  renderItemMenuActions,
  allowItemMenuActionsWhenInactive = false,
  renderSelectedItemMenuActions,
  remoteSearch = false,
  error,
  renderItemTooltip,
  tooltipDelay = 400,
}: ListSelectorProps) {
  const isSingleSelection = maxSelections === 1;

  const {
    searchTerm,
    setSearchTerm,
    handleKeyDown,
    handleKeyUp,
    clearSearch,
  } = useDebouncedSearch({
    value: controlledSearch,
    onSearchChange,
    delay: searchDebounceDelay,
    searchMode,
  });

  const [fullCatalog, setFullCatalog] = useState<ListSelectorItem[] | null>(null);
  const [isFetchingAll, setIsFetchingAll] = useState(false);
  const [expandedCategories, setExpandedCategories] = useState<Record<string, boolean>>({});

  const sourceItems = useMemo(
    () => fullCatalog || allItems || items,
    [fullCatalog, allItems, items]
  );

  const categories = useMemo(() => {
    const map: Record<string, ListSelectorItem[]> = {};

    if (categoriesList && categoriesList.length > 0) {
      categoriesList.forEach((cat) => {
        map[cat] = [];
      });
    }

    sourceItems.forEach((item) => {
      const cat = item.category || "General";
      if (!map[cat]) map[cat] = [];
      map[cat].push(item);
    });

    return map;
  }, [sourceItems, categoriesList]);

  const allSourceIds = useMemo(
    () => sourceItems.filter((item) => !item.disabled).map((item) => item.id),
    [sourceItems],
  );
  const allKnownItems = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    sourceItems.forEach((it) => map.set(it.id, it));
    // La representación seleccionada puede contener estado contextual
    // (por ejemplo una asignación temporalmente bloqueada) y debe prevalecer.
    selectedItems?.forEach((it) => map.set(it.id, it));
    return Array.from(map.values());
  }, [selectedItems, sourceItems]);
  const isAllSelected = allSourceIds.length > 0 && allSourceIds.every((id) => selectedIds.includes(id));
  const effectiveHasNextPage = fullCatalog ? false : hasNextPage;

  const isServerSearch = Boolean(onSearchChange) || Boolean(remoteSearch);
  const isSearchPending = isServerSearch && searchTerm.trim() !== (controlledSearch ?? "").trim();
  const effectiveLoading = isLoading || isSearchPending;

  const handleToggleSelectAll = async () => {
    if (disabled || readOnly || isFetchingAll) return;

    if (isAllSelected) {
      if (isServerSearch) {
        // En búsqueda remota, deseleccionar solo los elementos de la página actual
        const currentSourceIdSet = new Set(allSourceIds);
        onSelectionChange(selectedIds.filter((id) => !currentSourceIdSet.has(id)));
      } else {
        onSelectionChange([]);
      }
    } else {
      if (onFetchAll) {
        try {
          setIsFetchingAll(true);
          const all = await Promise.resolve(onFetchAll(searchTerm.trim() || undefined));
          setFullCatalog(all);
          const selectableIds = all.filter((item) => !item.disabled).map((item) => item.id);
          onSelectionChange(Array.from(new Set([...selectedIds, ...selectableIds])));
        } catch (err) {
          console.error("Error fetching all items for selection:", err);
        } finally {
          setIsFetchingAll(false);
        }
        return;
      }
      onSelectionChange(Array.from(new Set([...selectedIds, ...allSourceIds])));
    }
  };

  const filteredCategories = useMemo(() => {
    const map: Record<string, ListSelectorItem[]> = {};

    if (categoriesList && categoriesList.length > 0) {
      categoriesList.forEach((cat) => {
        map[cat] = [];
      });
    }

    if (isSearchPending) {
      return map;
    }

    let visibleItems = items;
    if (!isServerSearch && searchTerm.trim()) {
      const q = normalizeSearchText(searchTerm);
      visibleItems = items.filter(
        (it) =>
          normalizeSearchText(it.name).includes(q) ||
          (it.secondaryText && normalizeSearchText(it.secondaryText).includes(q)) ||
          (it.category && normalizeSearchText(it.category).includes(q))
      );
    }

    visibleItems.forEach((item) => {
      const cat = item.category || "General";
      if (!map[cat]) map[cat] = [];
      map[cat].push(item);
    });

    return map;
  }, [items, searchTerm, categoriesList, isServerSearch, isSearchPending]);


  const activeCategories = Object.keys(filteredCategories);
  const shouldGroup =
    groupByCategory !== undefined
      ? groupByCategory
      : activeCategories.length > 1 || (categoriesList && categoriesList.length > 1);
  const showActionBar = !hideActions && (
    shouldGroup
    || selectedIds.length > 0
    || (maxSelections !== 1 && !readOnly)
  );

  const filteredFlatItems = useMemo(() => {
    if (isSearchPending) return [];
    if (isServerSearch || !searchTerm.trim()) return items;

    const q = normalizeSearchText(searchTerm);
    return items.filter(
      (it) =>
        normalizeSearchText(it.name).includes(q) ||
        (it.secondaryText && normalizeSearchText(it.secondaryText).includes(q)) ||
        (it.category && normalizeSearchText(it.category).includes(q))
    );
  }, [items, searchTerm, isServerSearch, isSearchPending]);

  const initialPinnedIdsRef = useRef<string[] | null>(null);
  // Congelar la selección inicial cuando el catálogo termina de cargar, incluso
  // cuando está vacía. De lo contrario, la primera selección del usuario se
  // interpreta como inicial y salta inesperadamente al comienzo de la lista.
  if (initialPinnedIdsRef.current === null && !isLoading) {
    initialPinnedIdsRef.current = [...selectedIds];
  }
  const pinnedIds = initialPinnedIdsRef.current ?? [];

  const visibleOrderedItems = useMemo(() => {
    if (isSearchPending) return [];

    // Durante una búsqueda, la respuesta recibida es la única fuente visible:
    // no se inyectan selecciones que no coincidan con el filtro. Sin búsqueda,
    // la selección inicial sí se fija arriba también en catálogos remotos.
    if (searchTerm.trim()) {
      if (!shouldGroup) {
        return filteredFlatItems;
      }
      const result: ListSelectorItem[] = [];
      Object.values(filteredCategories).forEach((catItems) => {
        result.push(...catItems);
      });
      return result;
    }

    // Si hay paginación tradicional numerada y la página es > 1, mostrar exclusivamente los registros de esa página en su orden canónico
    const isPagingBeyondFirst = Boolean(pagination && pagination.page > 1);
    if (isPagingBeyondFirst) {
      if (!shouldGroup) {
        return filteredFlatItems;
      }
      const result: ListSelectorItem[] = [];
      Object.values(filteredCategories).forEach((catItems) => {
        result.push(...catItems);
      });
      return result;
    }

    // Sin búsqueda activa (en página 1 o con scroll infinito): ubicar los elementos asignados inicialmente al tope de la lista
    const pinnedItemsMap = new Map<string, ListSelectorItem>();
    items.forEach((it) => {
      if (pinnedIds.includes(it.id)) pinnedItemsMap.set(it.id, it);
    });
    if (selectedItems) {
      selectedItems.forEach((it) => {
        if (pinnedIds.includes(it.id)) pinnedItemsMap.set(it.id, it);
      });
    }

    const pinnedList = pinnedIds
      .map((id) => pinnedItemsMap.get(id))
      .filter((it): it is ListSelectorItem => Boolean(it));

    if (!shouldGroup) {
      // Excluir los fijados iniciales del resto de la lista para evitar duplicados
      const unpinnedFlat = filteredFlatItems.filter((it) => !pinnedIds.includes(it.id));
      return [...pinnedList, ...unpinnedFlat];
    }

    const result: ListSelectorItem[] = [];
    Object.values(filteredCategories).forEach((catItems) => {
      const catPinned = catItems
        .filter((it) => pinnedIds.includes(it.id))
        .map((it) => pinnedItemsMap.get(it.id) ?? it);
      const catUnpinned = catItems.filter((it) => !pinnedIds.includes(it.id));
      result.push(...catPinned, ...catUnpinned);
    });
    return result;
  }, [shouldGroup, filteredFlatItems, filteredCategories, pinnedIds, selectedItems, items, searchTerm, isSearchPending, pagination?.page]);

  const adaptiveHeight = useAdaptiveFullscreenSelectorHeight({
    height,
    maxHeight,
    hasPanelHeader: Boolean(panelLabel),
  });

  const itemDisabledById = useMemo(
    () => new Map(allKnownItems.map(item => [item.id, Boolean(item.disabled)])),
    [allKnownItems],
  );
  const toggleItem = useRangeSelection({
    orderedIds: visibleOrderedItems.map(item => item.id),
    selectedIds,
    onSelectionChange,
    isItemDisabled: id => itemDisabledById.get(id) === true,
    disabled: disabled || readOnly,
    maxSelections,
  });


  const toggleCategoryExpand = (cat: string) => {
    setExpandedCategories((prev) => ({
      ...prev,
      [cat]: !prev[cat],
    }));
  };

  const deselectCategory = (catName: string) => {
    if (disabled || readOnly) return;
    const catItemIds = (categories[catName] || [])
      .filter((item) => !item.disabled)
      .map((item) => item.id);
    onSelectionChange(selectedIds.filter((id) => !catItemIds.includes(id)));
  };

  const deselectAllRemovable = () => {
    if (disabled || readOnly) return;
    const protectedIds = new Set(
      allKnownItems.filter((item) => item.disabled).map((item) => item.id),
    );
    onSelectionChange(selectedIds.filter((id) => protectedIds.has(id)));
  };

  return (
    <div
      className={cn(
        "flex min-h-0 min-w-0 w-full flex-col gap-3 select-none text-slate-800",
        disabled && "opacity-75",
        className
      )}
    >
      {/* Label Header */}
      {label && (
        <div className="flex shrink-0 items-center justify-between gap-2">
          <FormLayout.Title>
            {label}
            {required && <span className="text-orange-500 ml-1 font-bold">*</span>}
          </FormLayout.Title>
        </div>
      )}

      {/* Search Input Bar */}
      {!hideSearch && (
        <SelectorSearchInput
          value={searchTerm}
          disabled={disabled}
          onChange={setSearchTerm}
          onKeyDown={handleKeyDown}
          onKeyUp={handleKeyUp}
          onClear={clearSearch}
          placeholder={searchPlaceholder}
          endSlot={searchEndSlot}
        />
      )}

      {/* Subheader: Category Carousel + Select All */}
      {showActionBar && (
        <div className="flex shrink-0 items-center justify-between gap-2 min-h-[32px]">
          <div className="flex-1 min-w-0 pr-2">
            <CarouselOverflow>
              <div className="flex items-center gap-1.5 py-0.5">
                {shouldGroup ? (
                  Object.entries(categories).map(([cat, catItems]) => {
                    const selectedInCat = catItems.filter((it) => selectedIds.includes(it.id)).length;
                    return (
                      <CategoryFilterPill
                        key={cat}
                        cat={cat}
                        selectedCount={selectedInCat}
                        catItems={catItems}
                        selectedIds={selectedIds}
                        disabled={disabled}
                        readOnly={readOnly}
                        toggleItem={toggleItem}
                        deselectCategory={deselectCategory}
                      />
                    );
                  })
                ) : (
                  selectedIds.length > 0 && (
                    <CategoryFilterPill
                      cat="Todo"
                      label="Seleccionado"
                      selectedCount={selectedIds.length}
                      catItems={allKnownItems}
                      selectedIds={selectedIds}
                      disabled={disabled}
                      readOnly={readOnly}
                      toggleItem={toggleItem}
                      deselectCategory={deselectAllRemovable}
                    />
                  )
                )}
              </div>
            </CarouselOverflow>
          </div>

          {/* Select All / Deselect All / Limit indicator */}
          {maxSelections === 1 || readOnly ? null : (
            <button
              type="button"
              disabled={disabled || isFetchingAll}
              onClick={handleToggleSelectAll}
              className="text-placeholder-color flex items-center gap-2 hover:text-slate-700 !bg-transparent transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-60"
            >
              {isFetchingAll ? (
                <Loader type="spinner" size={14} color="var(--text-secondary-color, #64748b)" withWrapper={false} />
              ) : (
                <div
                  className={cn(
                    "w-4 h-4 rounded flex items-center justify-center border transition-all shrink-0",
                    isAllSelected
                      ? disabled
                        ? "bg-zinc-300 border-zinc-300 text-zinc-600 shadow-none"
                        : "bg-gray-900 border-zinc-900 text-white shadow-2xs"
                      : disabled
                        ? "border-zinc-200 bg-zinc-100"
                        : "border-zinc-300 bg-white"
                  )}
                >
                  {isAllSelected && <CheckIcon className="w-3 h-3 stroke-[3]" />}
                </div>
              )}
              <SelectorActionLabel>
                {isFetchingAll
                  ? "Seleccionando todos..."
                  : maxSelections
                    ? `Máx. ${maxSelections} elementos`
                    : isServerSearch
                      ? "Seleccionar esta página"
                      : "Seleccionar todo"}
              </SelectorActionLabel>
            </button>
          )}
        </div>
      )}


      {/* Lista de Ítems Virtualizada */}
      {Boolean(error) && items.length > 0 && (
        <p role="alert" className="text-secondary-color text-sm">
          {typeof error === 'string' ? error : error instanceof Error ? error.message : 'No se pudieron actualizar las opciones. Reintente la operación.'}
        </p>
      )}
      {error && items.length === 0 ? (
        <SelectorPanel
          label={panelLabel}
          count={panelCount ?? items.length}
          height={adaptiveHeight.height ?? adaptiveHeight.maxHeight}
          maxHeight={adaptiveHeight.maxHeight}
          minHeight={minHeight}
          scrollable={false}
          hasBorder={variant !== "minimal"}
          className={cn("flex flex-col items-center justify-center p-6 text-center", variant === "minimal" && "!bg-transparent !shadow-none !border-none")}
        >
          <div className="w-full flex flex-col items-center justify-center gap-2.5 text-center text-xs text-rose-500 select-none">
            <span>
              {typeof error === "string"
                ? error
                : error instanceof Error
                  ? error.message
                  : "Error al cargar opciones."}
            </span>
          </div>
        </SelectorPanel>
      ) : effectiveLoading ? (
        <SelectorPanel
          label={panelLabel}
          count={panelCount ?? items.length}
          height={adaptiveHeight.height ?? adaptiveHeight.maxHeight}
          maxHeight={adaptiveHeight.maxHeight}
          minHeight={minHeight}
          scrollable={false}
          hasBorder={variant !== "minimal"}
          className={cn("flex flex-col items-center justify-center p-6", variant === "minimal" && "!bg-transparent !shadow-none !border-none")}
          isLoading={true}
        >
          <div className="w-full flex flex-col items-center justify-center gap-2.5 text-center text-xs text-secondary-color select-none animate-in fade-in duration-200">
            <Loader type="spinner" size={24} color="var(--text-secondary-color, #64748b)" withWrapper={false} />
            <span>{searchTerm ? `Buscando "${searchTerm}"...` : "Cargando elementos..."}</span>
          </div>
        </SelectorPanel>
      ) : visibleOrderedItems.length === 0 ? (
        <SelectorPanel
          label={panelLabel}
          count={panelCount ?? 0}
          height={adaptiveHeight.height ?? adaptiveHeight.maxHeight}
          maxHeight={adaptiveHeight.maxHeight}
          minHeight={minHeight}
          scrollable={Boolean(effectiveHasNextPage)}
          hasNextPage={effectiveHasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          hasBorder={variant !== "minimal"}
          className={cn("flex flex-col items-center justify-center p-6", variant === "minimal" && "!bg-transparent !shadow-none !border-none")}
        >
          <div className="w-full flex flex-col items-center justify-center gap-2 text-center text-xs text-placeholder-color select-none animate-in fade-in duration-200">
            {emptyIcon || <EmptyListIcon className="w-6 h-6 text-placeholder-color opacity-50" />}
            <span>{searchTerm ? `No se encontraron ítems para "${searchTerm}"` : "Sin elementos disponibles"}</span>
            {!searchTerm && !disabled && !readOnly && emptyCreateAction && (
              <EmptyEntityCreateLink action={emptyCreateAction} />
            )}
          </div>
        </SelectorPanel>
      ) : !shouldGroup ? (
        /* Lista Plana Virtualizada con TanStack Virtual */
        <SelectorPanel
          label={panelLabel}
          count={panelCount ?? visibleOrderedItems.length}
          height={adaptiveHeight.height}
          maxHeight={adaptiveHeight.maxHeight}
          minHeight={minHeight}
          scrollable={false}
          hasBorder={variant !== "minimal"}
          className={cn(variant === "minimal" ? "!bg-transparent !shadow-none !border-none !p-0" : "p-1")}
          hasItems={visibleOrderedItems.length > 0}
        >
          <VirtualizedList<ListSelectorItem>
            items={visibleOrderedItems}
            minHeight={minHeight === 'compact' || adaptiveHeight.maxHeight === 'compact' ? 'compact' : undefined}
            estimateSize={variant === "minimal" ? 40 : 44}
            overscan={6}
            gap={variant === "minimal" ? 2 : 5}
            hasNextPage={effectiveHasNextPage}
            isFetchingNextPage={fullCatalog ? false : isFetchingNextPage}
            fetchNextPage={fullCatalog ? undefined : fetchNextPage}
            isLoading={effectiveLoading || isFetchingAll}
            scrollResetKey={searchTerm}
            renderItem={(item) => {
              const isSelected = selectedIds.includes(item.id);
              const isItemDisabled = disabled || Boolean(item.disabled);
              const tooltipContent = renderItemTooltip?.(item);

              if (variant === "minimal") {
                const minimalItem = (
                  <DashboardListItem
                    key={item.id}
                    title={item.name}
                    subtitle={item.secondaryText}
                    tag={item.badge}
                    tagTone={item.badgeVariant}
                    rightSlot={item.statusIndicator}
                    selected={isSelected}
                    className={isItemDisabled ? "opacity-60 cursor-not-allowed" : readOnly ? "cursor-default" : undefined}
                    onClick={isItemDisabled || readOnly ? undefined : () => toggleItem(item.id)}
                  />
                );

                if (tooltipContent) {
                  return (
                    <UiTooltip
                      key={item.id}
                      text={tooltipContent}
                      delay={tooltipDelay}
                      variant="themed"
                      side="right"
                      align="start"
                      triggerClassName="block w-full"
                    >
                      {minimalItem}
                    </UiTooltip>
                  );
                }

                return minimalItem;
              }

              return (
                <SelectorItemRow
                  key={item.id}
                  item={item}
                  isSelected={isSelected}
                  disabled={isItemDisabled}
                  readOnly={readOnly}
                  onClick={(e) => {
                    if (isItemDisabled || readOnly) return;
                    toggleItem(item.id, e.shiftKey);
                  }}
                  secondaryAction={isSelected && renderSelectedItemAction ? renderSelectedItemAction(item) : undefined}
                  menuActions={[
                    ...(renderItemMenuActions?.(item) ?? []),
                    ...(isSelected ? renderSelectedItemMenuActions?.(item) ?? [] : []),
                  ]}
                  allowMenuActionsWhenInactive={allowItemMenuActionsWhenInactive}
                  tooltipContent={tooltipContent}
                  tooltipDelay={tooltipDelay}
                  selectionIndicator={hideSelectionIndicator ? undefined : (
                    isSingleSelection ? (
                      <RadioIndicator isSelected={isSelected} disabled={isItemDisabled} readOnly={readOnly} />
                    ) : (
                      <CheckboxIndicator isSelected={isSelected} disabled={isItemDisabled} readOnly={readOnly} />
                    )
                  )}
                />
              );
            }}
          />
        </SelectorPanel>
      ) : (
        /* Acordeones por Categorías */
        <SelectorPanel
          label={panelLabel}
          count={panelCount ?? visibleOrderedItems.length}
          height={adaptiveHeight.height}
          maxHeight={adaptiveHeight.maxHeight}
          minHeight={minHeight}
          hasBorder={variant !== "minimal"}
          className={cn(variant === "minimal" && "!bg-transparent !shadow-none !border-none !p-0")}
          hasNextPage={effectiveHasNextPage}
          isFetchingNextPage={fullCatalog ? false : isFetchingNextPage}
          fetchNextPage={fullCatalog ? undefined : fetchNextPage}
          isLoading={effectiveLoading || isFetchingAll}
          hasItems={items.length > 0}
        >
          {Object.entries(filteredCategories).map(([cat, catItems]) => {
            const isCollapsed = expandedCategories[cat] === true;

            return (
              <div key={cat} className={cn("rounded-xl overflow-hidden", variant === "minimal" ? "bg-transparent border-b border-soft rounded-none" : "border border-soft bg-white shadow-2xs")}>
                {/* Category Header */}
                <button
                  type="button"
                  onClick={() => toggleCategoryExpand(cat)}
                  className="w-full flex items-center justify-between px-3.5 py-2.5 hover:bg-gray-50/80 transition-colors text-xs font-semibold text-slate-800 cursor-pointer"
                >
                  <span className="text-slate-900">{cat}</span>

                  <ChevronDownIcon
                    className={cn(
                      "w-3.5 h-3.5 text-placeholder-color transition-transform duration-200",
                      isCollapsed && "-rotate-90"
                    )}
                  />
                </button>

                {/* Items inside category */}
                {!isCollapsed && (
                  <div className={cn("p-1.5 space-y-1 w-full", variant === "minimal" ? "bg-transparent" : "border-t border-soft bg-gray-50/30")}>
                    {catItems.length === 0 ? (
                      <div className="py-3 text-center text-xs text-placeholder-color italic">
                        Sin elementos en esta categoría
                      </div>
                    ) : (
                      catItems.map((item) => {
                        const isSelected = selectedIds.includes(item.id);
                        const isItemDisabled = disabled || Boolean(item.disabled);
                        const tooltipContent = renderItemTooltip?.(item);

                        if (variant === "minimal") {
                          const minimalItem = (
                            <DashboardListItem
                              key={item.id}
                              title={item.name}
                              subtitle={item.secondaryText}
                              tag={item.badge}
                              tagTone={item.badgeVariant}
                              rightSlot={item.statusIndicator}
                              selected={isSelected}
                              className={isItemDisabled ? "opacity-60 cursor-not-allowed" : readOnly ? "cursor-default" : undefined}
                              onClick={isItemDisabled || readOnly ? undefined : () => toggleItem(item.id)}
                            />
                          );

                          if (tooltipContent) {
                            return (
                              <UiTooltip
                                key={item.id}
                                text={tooltipContent}
                                delay={tooltipDelay}
                                variant="themed"
                                side="right"
                                align="start"
                                triggerClassName="block w-full"
                              >
                                {minimalItem}
                              </UiTooltip>
                            );
                          }

                          return minimalItem;
                        }

                        return (
                          <SelectorItemRow
                            key={item.id}
                            item={item}
                            isSelected={isSelected}
                            disabled={isItemDisabled}
                            readOnly={readOnly}
                            onClick={(e) => toggleItem(item.id, e.shiftKey)}
                            secondaryAction={isSelected && renderSelectedItemAction ? renderSelectedItemAction(item) : undefined}
                            menuActions={[
                              ...(renderItemMenuActions?.(item) ?? []),
                              ...(isSelected ? renderSelectedItemMenuActions?.(item) ?? [] : []),
                            ]}
                            allowMenuActionsWhenInactive={allowItemMenuActionsWhenInactive}
                            tooltipContent={tooltipContent}
                            tooltipDelay={tooltipDelay}
                            selectionIndicator={hideSelectionIndicator ? undefined : (
                              isSingleSelection ? (
                                <RadioIndicator isSelected={isSelected} disabled={isItemDisabled} readOnly={readOnly} />
                              ) : (
                                <CheckboxIndicator isSelected={isSelected} disabled={isItemDisabled} readOnly={readOnly} />
                              )
                            )}
                          />
                        );
                      })
                    )}
                  </div>
                )}
              </div>
            );
          })}
        </SelectorPanel>
      )}

      {/* Pagination Footer */}
      {pagination && (
        <div className="pt-1">
          <Pagination
            minimal
            page={pagination.page}
            pageSize={pagination.pageSize}
            total={pagination.totalResults}
            onPageChange={pagination.onPageChange}
          />
        </div>
      )}
    </div>
  );
}

// Alias export for backward compatibility
export const ItemListSelector = ListSelector;
export default ListSelector;
