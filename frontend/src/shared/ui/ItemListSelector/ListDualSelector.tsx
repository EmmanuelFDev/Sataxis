import { Loader } from "@/components/ui/Loaders/Loader";
import { cn } from "@/lib/utils";
import { FormLayout } from "@/shared/ui/FormLayout";
import { VirtualizedList } from "@/shared/ui/VirtualizedList";
import { useDebouncedSearch } from "@/shared/hooks/useDebouncedSearch";
import { useSelectorInfiniteScroll } from '@/shared/hooks/useSelectorInfiniteScroll';
import { isValidElement, useContext, useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { SplitLayoutContext } from "@/shared/ui/SplitLayout/SplitLayoutContext";
import { TableButtonDropdown } from "@/components/shared/tables/TableButtonDropdown";
import { DropdownListItem } from "@/components/ui/DropdownListLayout";
import { UiTooltip } from "@/components/tooltip/tooltip";
import { normalizeSearchText } from "@/shared/utils/textSearch";
import { Pagination } from "../Pagination/Pagination";
import { ListSelectorItem, ListSelectorPaginationProps, SelectorActionLabel } from "./ListSelector";
import { SelectorItemRow } from "./SelectorItemRow";
import { SelectorPanel } from "./SelectorPanel";
import {
  DEFAULT_SELECTOR_MAX_HEIGHT,
  DEFAULT_SELECTOR_MIN_HEIGHT,
  parseHeightDimension,
} from "./heightUtils";

import { ChevronLeft, ChevronRight } from "lucide-react";
import { useDualListTransfer } from "./useDualListTransfer";
import { SelectorSearchInput } from "./SelectorSearchInput";
import { useAdaptiveFullscreenSelectorHeight } from "./useAdaptiveFullscreenSelectorHeight";
import {
  EmptyEntityCreateLink,
  type EmptyEntityCreateAction,
} from "@/shared/navigation/EmptyEntityCreateLink";
import type { EntityListNavigationKind } from "@/shared/navigation/entityListNavigation";

// ─── Icons ─────────────────────────────────────────────────────────────────
const CrossIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="M18 6 6 18" /><path d="m6 6 12 12" />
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

export interface ListDualSelectorProps {
  /** Full pool of all available items / current pages */
  items: ListSelectorItem[];
  /** Complete catalog of items for full selection across all pages */
  allItems?: ListSelectorItem[];
  /** Pre-loaded / currently selected items */
  selectedItems?: ListSelectorItem[];
  /** Marks only the added-items panel as invalid. */
  addedPanelInvalid?: boolean;
  /** Callback opcional para cargar todo el catálogo bajo demanda (con filtro de búsqueda si existe) */
  onFetchAll?: (search?: string) => Promise<ListSelectorItem[]> | ListSelectorItem[];
  /** Currently selected / "added" item IDs */
  selectedIds: string[];
  /** Called whenever the selection changes */
  onSelectionChange: (ids: string[]) => void;
  availableLabel?: string;
  addedLabel?: string;
  /** Modo de transferencia: 'confirm' (por defecto, requiere confirmar con botones centrales) o 'immediate' (agrega/quita al clickear row) */
  transferMode?: 'confirm' | 'immediate';
  /** Notificación de IDs marcados en la columna de agregados */
  onMarkedAddedIdsChange?: (ids: string[]) => void;
  /** Notificación de IDs marcados en la columna de disponibles */
  onMarkedAvailableIdsChange?: (ids: string[]) => void;
  /** Texto personalizado para el estado vacío del panel de disponibles. Por defecto: 'Sin elementos disponibles' */
  emptyAvailableText?: string;
  /** Texto personalizado para el estado vacío del panel de agregados. Por defecto: 'Sin elementos agregados' */
  emptyAddedText?: string;
  searchPlaceholder?: string;
  /** Control contextual compacto ubicado junto al buscador (por ejemplo, filtro u orden). */
  searchTrailing?: ReactNode;
  search?: string;
  onSearchChange?: (search: string) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  className?: string;
  /** Optional label shown as a header row with a selected-count badge */
  label?: string;
  /** Subtítulo o descripción contextual opcional mostrado debajo de label */
  subtitle?: ReactNode;
  /** Disables all interactions when true */
  disabled?: boolean;
  /** Permite consultar y buscar, pero impide agregar o quitar asignaciones. */
  readOnly?: boolean;
  transferPermissions?: {
    add: (id: string) => boolean;
    remove: (id: string) => boolean;
  };
  /** Configuración opcional de paginación tradicional */
  pagination?: ListSelectorPaginationProps;
  /** Infinite scroll support */
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  totalAvailable?: number;
  /** Seleccionados que pertenecen al resultado filtrado completo, antes de paginar. */
  selectedInAvailableTotal?: number;
  /** Modo de búsqueda: 'debounce' (automático con delay) o 'submit' (solo al presionar Enter) */
  searchMode?: "debounce" | "submit";
  /** Delay en ms para búsqueda por debounce (por defecto 400ms) */
  searchDebounceDelay?: number;
  /** Ícono opcional personalizado para estados vacíos */
  emptyIcon?: ReactNode;
  /** Enlace opcional para abrir el alta de la entidad en una nueva pestaña cuando no hay elementos disponibles. */
  emptyCreateAction?: EmptyEntityCreateAction | EntityListNavigationKind;
  /** Renderiza una acción adicional agnóstica para los elementos seleccionados */
  renderSelectedItemAction?: (item: ListSelectorItem) => ReactNode;
  /** Acciones de menú disponibles para cualquier elemento de ambos paneles. */
  renderItemMenuActions?: (item: ListSelectorItem) => readonly ReactNode[];
  /** Acciones de menú adicionales disponibles sólo en el panel de Agregados. */
  renderSelectedItemMenuActions?: (item: ListSelectorItem) => readonly ReactNode[];
  /** Renderizador opcional de tooltip contextual para cada ítem */
  renderItemTooltip?: (item: ListSelectorItem) => ReactNode | null;
  /** Delay en ms antes de mostrar el tooltip (por defecto 300ms) */
  tooltipDelay?: number;
  /** Acciones globales para disponibles cuando hay más de 1 elemento marcado */
  availableBulkActions?: (DualSelectorBulkAction | ReactNode)[];
  /** Acciones globales para agregados cuando hay más de 1 elemento marcado */
  addedBulkActions?: (DualSelectorBulkAction | ReactNode)[];
}

export interface DualSelectorBulkAction {
  label: ReactNode;
  icon?: ReactNode;
  onClick?: (markedIds: string[]) => void;
  isDisabled?: boolean;
  disabled?: boolean;
  isDanger?: boolean;
}

// Alias for backward compatibility
export type DualSelectionProps = ListDualSelectorProps;

export function ListDualSelector({
  items,
  allItems,
  selectedItems,
  addedPanelInvalid = false,
  onFetchAll,
  selectedIds,
  onSelectionChange,
  availableLabel = "Disponibles",
  addedLabel = "Agregados",
  transferMode = "confirm",
  availableBulkActions,
  addedBulkActions,
  onMarkedAddedIdsChange,
  onMarkedAvailableIdsChange,
  emptyAvailableText = "Sin elementos disponibles",
  emptyAddedText = "Sin elementos agregados",
  searchPlaceholder = "Buscar...",
  searchTrailing,
  search: controlledSearch,
  onSearchChange,
  maxHeight = DEFAULT_SELECTOR_MAX_HEIGHT,
  minHeight = DEFAULT_SELECTOR_MIN_HEIGHT,
  className = "",
  label,
  subtitle,
  disabled = false,
  readOnly = false,
  transferPermissions,
  pagination,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  totalAvailable,
  selectedInAvailableTotal,
  searchMode = "debounce",
  searchDebounceDelay = 500,
  emptyIcon,
  emptyCreateAction,
  renderSelectedItemAction,
  renderItemMenuActions,
  renderSelectedItemMenuActions,
  renderItemTooltip,
  tooltipDelay = 400,
}: ListDualSelectorProps) {
  const emptyAvailableScroll = useSelectorInfiniteScroll({ hasNextPage, isFetchingNextPage, isLoading, fetchNextPage });
  const {
    searchTerm: currentSearch,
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

  const [fetchedItems, setFetchedItems] = useState<ListSelectorItem[]>([]);
  const [rememberedItems, setRememberedItems] = useState<ListSelectorItem[]>([]);
  const [isFetchingAll, setIsFetchingAll] = useState(false);

  useEffect(() => {
    const incomingItems = [...(allItems || items), ...fetchedItems, ...(selectedItems ?? [])];
    if (incomingItems.length === 0) return;

    setRememberedItems((current) => {
      const itemMap = new Map(current.map((item) => [item.id, item]));
      let changed = false;

      for (const item of incomingItems) {
        if (itemMap.get(item.id) !== item) {
          itemMap.set(item.id, item);
          changed = true;
        }
      }

      return changed ? Array.from(itemMap.values()) : current;
    });
  }, [allItems, fetchedItems, items, selectedItems]);

  const sourceItems = useMemo(() => {
    const itemMap = new Map<string, ListSelectorItem>();
    for (const item of rememberedItems) {
      itemMap.set(item.id, item);
    }
    const base = allItems || items;
    for (const item of base) {
      itemMap.set(item.id, item);
    }
    for (const item of fetchedItems) {
      itemMap.set(item.id, item);
    }
    if (selectedItems) {
      for (const item of selectedItems) {
        itemMap.set(item.id, item);
      }
    }
    return Array.from(itemMap.values());
  }, [allItems, items, fetchedItems, rememberedItems, selectedItems]);

  // Los ítems hidratados que se quitan localmente deben volver a Disponibles,
  // aunque la consulta del servidor todavía los considere asignados hasta guardar.
  const availableItems = useMemo(() => {
    const selectedSet = new Set(selectedIds);
    const seen = new Set<string>();
    const result: ListSelectorItem[] = [];
    for (const it of [...items, ...(selectedItems ?? [])]) {
      if (!selectedSet.has(it.id) && !seen.has(it.id)) {
        seen.add(it.id);
        result.push(it);
      }
    }
    return result;
  }, [items, selectedIds, selectedItems]);

  const addedItems = useMemo(() => {
    const selectedSet = new Set(selectedIds);
    const seen = new Set<string>();
    const result: ListSelectorItem[] = [];
    for (const it of sourceItems) {
      if (selectedSet.has(it.id) && !seen.has(it.id)) {
        seen.add(it.id);
        result.push(it);
      }
    }
    return result;
  }, [sourceItems, selectedIds]);

  // Filter pools by search term (only in client-side mode, or for addedItems)
  const filterBySearch = (list: ListSelectorItem[], term: string) => {
    if (!term.trim()) return list;
    const q = normalizeSearchText(term);
    return list.filter(
      (it) =>
        normalizeSearchText(it.name).includes(q) ||
        (it.secondaryText && normalizeSearchText(it.secondaryText).includes(q)) ||
        (it.category && normalizeSearchText(it.category).includes(q))
    );
  };

  const filteredAvailable = useMemo(() => {
    const visible = filterBySearch(availableItems, currentSearch);
    return transferPermissions
      ? visible.map(item => transferPermissions.add(item.id) ? item : { ...item, disabled: true })
      : visible;
  }, [availableItems, currentSearch, transferPermissions]);
  const filteredAdded = useMemo(() => {
    const visible = filterBySearch(addedItems, currentSearch);
    return transferPermissions && !addedBulkActions?.length
      ? visible.map(item => transferPermissions.remove(item.id) ? item : { ...item, disabled: true })
      : visible;
  }, [addedItems, addedBulkActions?.length, currentSearch, transferPermissions]);
  const showAdd = !transferPermissions || availableItems.some(item => transferPermissions.add(item.id));
  const showRemove = !transferPermissions || addedItems.some(item => transferPermissions.remove(item.id));
  const applySelection = (ids: string[]) => {
    if (transferPermissions) {
      const additions = ids.filter(id => !selectedIds.includes(id) && transferPermissions.add(id));
      const retained = selectedIds.filter(id => ids.includes(id) || !transferPermissions.remove(id));
      const next = [...retained, ...additions];
      if (next.length !== selectedIds.length || additions.length) onSelectionChange(next);
      return;
    }
    onSelectionChange(ids);
  };

  const splitLayout = useContext(SplitLayoutContext);
  const isBoundedModal = splitLayout?.layoutMode === 'modal' && !splitLayout?.isNavigatedView && !splitLayout?.isMaximized;
  const adaptiveHeight = useAdaptiveFullscreenSelectorHeight({
    maxHeight,
    capAutoHeight: true,
  });
  const isCompact = minHeight === 'compact' || adaptiveHeight.maxHeight === 'compact';
  const parsedMin = parseHeightDimension(minHeight);
  const parsedMax = parseHeightDimension(adaptiveHeight.maxHeight);
  const parsedHeight = parseHeightDimension(adaptiveHeight.height);

  // Ambos paneles comparten el viewport canónico de cinco filas.
  const preferredRowHeight = isCompact
    ? undefined
    : parsedHeight.styleValue ?? parsedMax.styleValue;

  // Hook de transferencia confirmada y marcas locales
  const {
    markedAvailableIds,
    markedAddedIds,
    toggleAvailableItem,
    toggleAddedItem,
    transferAvailableItem,
    transferAddedItem,
    confirmAdd,
    confirmRemove,
    clearAvailableMarks,
    clearAddedMarks,
    markAllAvailable,
    markAllAdded,
  } = useDualListTransfer({
    selectedIds,
    onSelectionChange: applySelection,
    availableItems: filteredAvailable,
    addedItems: filteredAdded,
    disabled,
    readOnly,
    isLoading: isLoading || isFetchingAll,
    onMarkedAddedIdsChange,
    onMarkedAvailableIdsChange,
  });

  const markedAvailableSet = useMemo(() => new Set(markedAvailableIds), [markedAvailableIds]);
  const markedAddedSet = useMemo(() => new Set(markedAddedIds), [markedAddedIds]);
  const removableMarkCount = transferPermissions
    ? markedAddedIds.filter(transferPermissions.remove).length
    : markedAddedIds.length;

  const mergeSelectableAvailableIds = (fetched: ListSelectorItem[] = []) => Array.from(new Set([
    ...filteredAvailable
      .filter((item) => !item.disabled)
      .map((item) => item.id),
    ...fetched
      .filter((item) => !item.disabled && !selectedIds.includes(item.id) && (!transferPermissions || transferPermissions.add(item.id)))
      .map((item) => item.id),
  ]));

  // Modo inmediato: agregar o quitar unitario directo
  const addItem = (id: string) => {
    if (disabled || readOnly) return;
    if (transferPermissions && !transferPermissions.add(id)) return;
    if (sourceItems.find((item) => item.id === id)?.disabled) return;
    if (selectedIds.includes(id)) return;
    applySelection([...selectedIds, id]);
  };

  const removeItem = (id: string) => {
    if (disabled || readOnly) return;
    if (transferPermissions && !transferPermissions.remove(id)) return;
    if (sourceItems.find((item) => item.id === id)?.disabled) return;
    applySelection(selectedIds.filter((s) => s !== id));
  };

  // Modo inmediato: agregar todo
  const addAllImmediate = async () => {
    if (disabled || readOnly || isFetchingAll) return;
    if (onFetchAll) {
      try {
        setIsFetchingAll(true);
        const all = await onFetchAll(currentSearch.trim() || undefined);
        setFetchedItems((prev) => {
          const existingIds = new Set(prev.map((it) => it.id));
          const newItems = all.filter((it) => !existingIds.has(it.id));
          return newItems.length > 0 ? [...prev, ...newItems] : prev;
        });
        applySelection(Array.from(new Set([
          ...selectedIds,
          ...mergeSelectableAvailableIds(all),
        ])));
      } catch (err) {
        console.error("Error fetching all items for selection:", err);
      } finally {
        setIsFetchingAll(false);
      }
      return;
    }
    const allFilteredIds = filteredAvailable.filter((item) => !item.disabled).map((it) => it.id);
    applySelection(Array.from(new Set([...selectedIds, ...allFilteredIds])));
  };

  // Modo inmediato: quitar todo
  const removeAllImmediate = () => {
    if (disabled || readOnly) return;
    const addedIdsToRemove = filteredAdded.filter((item) => !item.disabled).map((it) => it.id);
    applySelection(selectedIds.filter((id) => !addedIdsToRemove.includes(id)));
  };

  // Modo confirmado: seleccionar todos en disponibles
  const handleSelectAllAvailable = async () => {
    if (disabled || readOnly || isFetchingAll || isLoading) return;
    if (onFetchAll) {
      try {
        setIsFetchingAll(true);
        const all = await onFetchAll(currentSearch.trim() || undefined);
        setFetchedItems((prev) => {
          const existingIds = new Set(prev.map((it) => it.id));
          const newItems = all.filter((it) => !existingIds.has(it.id));
          return newItems.length > 0 ? [...prev, ...newItems] : prev;
        });
        markAllAvailable(mergeSelectableAvailableIds(all));
      } catch (err) {
        console.error("Error fetching all items for selection:", err);
      } finally {
        setIsFetchingAll(false);
      }
      return;
    }
    const loadedAvailableIds = filteredAvailable.filter((item) => !item.disabled).map((it) => it.id);
    markAllAvailable(loadedAvailableIds);
  };

  const emptyAvailable = filteredAvailable.length === 0;
  const emptyAdded = filteredAdded.length === 0;
  const effectiveHasNextPage = hasNextPage;
  const resolvedTotalAvailable = totalAvailable ?? pagination?.totalResults;
  const effectiveAvailableTotal =
    resolvedTotalAvailable !== undefined
      ? Math.max(0, resolvedTotalAvailable - (selectedInAvailableTotal ?? selectedIds.length))
      : availableItems.length;

  const renderBulkActions = (
    actions: (DualSelectorBulkAction | ReactNode)[] | undefined,
    markedIds: string[]
  ) => {
    if (!actions || actions.length === 0 || markedIds.length <= 1) return null;

    const buttons = actions.map((action, idx) => {
      if (isValidElement(action)) {
        return action;
      }
      const bulkAct = action as DualSelectorBulkAction;
      return (
        <DropdownListItem
          key={idx}
          label={bulkAct.label}
          icon={bulkAct.icon}
          isDisabled={bulkAct.isDisabled ?? bulkAct.disabled ?? disabled ?? readOnly}
          isDanger={bulkAct.isDanger}
          onClick={() => bulkAct.onClick?.(markedIds)}
        />
      );
    });

    return (
      <div className="shrink-0 flex items-center animate-in fade-in duration-150">
        <TableButtonDropdown
          headerMode="none"
          buttons={buttons}
        />
      </div>
    );
  };

  return (
    <div
      className={cn(
        "flex flex-1 min-h-0 flex-col gap-3 select-none text-slate-800 w-full h-full",
        disabled && "opacity-75",
        className
      )}
    >
      {/* Optional Top Label */}
      <FormLayout.Header
        title={label}
        subtitle={subtitle}
        className="shrink-0"
      />

      {/* Shared search bar and optional contextual control */}
      <SelectorSearchInput
        value={currentSearch}
        disabled={disabled}
        onChange={setSearchTerm}
        onKeyDown={handleKeyDown}
        onKeyUp={handleKeyUp}
        onClear={clearSearch}
        placeholder={searchPlaceholder}
        endSlot={searchTrailing}
      />

      {/* Dual panels row */}
      <div
        className={cn(
          "flex items-stretch gap-3 w-full min-h-0",
          isCompact || preferredRowHeight !== undefined
            ? "flex-initial"
            : isBoundedModal
              ? "flex-[1_1_0px]"
              : "flex-1",
          parsedMin.className,
          parsedMax.className
        )}
        style={{
          maxHeight: parsedMax.styleValue,
          height: preferredRowHeight,
          minHeight: isCompact ? undefined : parsedMin.styleValue,
        }}
      >
        {/* ── Available Panel (Virtualizada) ─────────────────────── */}
        <SelectorPanel
          label={availableLabel}
          count={filteredAvailable.length}
          total={effectiveAvailableTotal}
          minHeight={isCompact ? 'compact' : undefined}
          maxHeight={isCompact ? 'compact' : undefined}
          scrollable={false}
          className="p-1 flex flex-col h-full flex-1 min-h-0"
          hasItems={!emptyAvailable}
          headerExtra={renderBulkActions(availableBulkActions, markedAvailableIds)}
          headerRight={
            showAdd && availableItems.length > 0 ? (
              transferMode === "confirm" ? (
                markedAvailableIds.length > 0 ? (
                  <button
                    type="button"
                    disabled={disabled || readOnly}
                    onClick={clearAvailableMarks}
                    className="text-placeholder-color font-normal hover:text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                  >
                    <SelectorActionLabel>Limpiar selección</SelectorActionLabel>
                  </button>
                ) : (
                  <button
                    type="button"
                    disabled={disabled || readOnly || isFetchingAll || isLoading}
                    onClick={handleSelectAllAvailable}
                    className="text-placeholder-color font-normal flex items-center gap-1.5 hover:text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                  >
                    {isFetchingAll && <Loader type="spinner" size={14} withWrapper={false} />}
                    <SelectorActionLabel>
                      {isFetchingAll
                        ? "Cargando..."
                        : onFetchAll
                          ? "Seleccionar todos"
                          : "Seleccionar todos los cargados"}
                    </SelectorActionLabel>
                  </button>
                )
              ) : (
                <button
                  type="button"
                  disabled={disabled || readOnly || isFetchingAll || isLoading}
                  onClick={addAllImmediate}
                  className="text-placeholder-color font-normal flex items-center gap-1.5 hover:text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {isFetchingAll && <Loader type="spinner" size={14} withWrapper={false} />}
                  <SelectorActionLabel>{isFetchingAll ? "Agregando todos..." : "Agregar todo"}</SelectorActionLabel>
                </button>
              )
            ) : undefined
          }
        >
          {isLoading && availableItems.length === 0 ? (
            <div
              className="h-full w-full flex-1 min-h-0 text-center text-xs text-placeholder-color flex flex-col items-center justify-center gap-3 py-8"
            >
              <Loader type="spinner" size={24} withWrapper={false} />
              <span>Cargando elementos...</span>
            </div>
          ) : emptyAvailable ? (
            <div
              {...emptyAvailableScroll}
              tabIndex={hasNextPage ? 0 : undefined}
              className="h-full w-full flex-1 min-h-0 text-center text-xs text-placeholder-color flex flex-col items-center justify-center gap-2 py-8"
            >
              {emptyIcon || <EmptyListIcon className="w-6 h-6 text-placeholder-color opacity-50" />}
              <span>
                {currentSearch ? `Sin resultados para "${currentSearch}"` : emptyAvailableText}
              </span>
              {!currentSearch && !disabled && !readOnly && emptyCreateAction && (
                <EmptyEntityCreateLink action={emptyCreateAction} />
              )}
            </div>
          ) : (
            <VirtualizedList<ListSelectorItem>
              items={filteredAvailable}
              minHeight={isCompact ? 'compact' : undefined}
              estimateSize={38}
              overscan={6}
              gap={3}
              hasNextPage={effectiveHasNextPage}
              isFetchingNextPage={isFetchingNextPage}
              fetchNextPage={fetchNextPage}
              isLoading={isLoading || isFetchingAll}
              scrollResetKey={currentSearch}

              renderItem={(item) => {
                const isItemDisabled = disabled || readOnly || Boolean(item.disabled);
                const isMarked = markedAvailableSet.has(item.id);
                return (
                  <SelectorItemRow
                    key={item.id}
                    item={item}
                    marked={isMarked}
                    disabled={isItemDisabled}
                    readOnly={readOnly}
                    compactStatus
                    onClick={(e) => {
                      if (isItemDisabled) return;
                      if (transferMode === "confirm") {
                        toggleAvailableItem(item.id, e.shiftKey);
                      } else {
                        addItem(item.id);
                      }
                    }}
                    onDoubleClick={() => {
                      if (isItemDisabled) return;
                      if (transferMode === "confirm") {
                        transferAvailableItem(item.id);
                      }
                    }}
                    tooltipContent={renderItemTooltip?.(item)}
                    tooltipDelay={tooltipDelay}
                    menuActions={renderItemMenuActions?.(item)}
                    action={
                      transferMode === "immediate" && (!transferPermissions || transferPermissions.add(item.id)) ? (
                        <ChevronRight
                          className={cn(
                            "w-3.5 h-3.5 shrink-0 transition-colors",
                            isItemDisabled
                              ? "text-zinc-300/60"
                              : "text-zinc-400 group-hover:text-zinc-600"
                          )}
                        />
                      ) : undefined
                    }
                  />
                );
              }}
            />
          )}
        </SelectorPanel>

        {/* Divider */}
        {transferMode === "confirm" ? (
          <div className="flex flex-col items-center justify-center gap-2 shrink-0 py-2">
            <div className="w-px flex-1 bg-zinc-200/80 rounded-full" />
            {showAdd && <UiTooltip
              text={
                markedAvailableIds.length > 0
                  ? `Agregar seleccionados (${markedAvailableIds.length})`
                  : "Agregar seleccionados"
              }
              side="top"
              align="center"
              delay={300}
            >
              <button
                style={{ border: '1px solid' }}
                type="button"
                disabled={disabled || readOnly || isLoading || isFetchingAll || markedAvailableIds.length === 0}
                onClick={confirmAdd}
                aria-label={
                  markedAvailableIds.length > 0
                    ? `Agregar seleccionados (${markedAvailableIds.length})`
                    : "Agregar seleccionados"
                }
                className={cn(
                  "w-7 h-7 p-0 rounded-full border border-soft flex items-center justify-center transition-all shadow-2xs",
                  disabled || readOnly || isLoading || isFetchingAll || markedAvailableIds.length === 0
                    ? "bg-slate-50 text-slate-400 cursor-not-allowed"
                    : "bg-white text-slate-800 hover:bg-slate-100 hover:border-slate-400 active:scale-95 cursor-pointer"
                )}
              >
                <ChevronRight size={14} strokeWidth={2} />
              </button>
            </UiTooltip>}
            {showRemove && <UiTooltip
              text={
                removableMarkCount > 0
                  ? `Quitar seleccionados (${removableMarkCount})`
                  : "Quitar seleccionados"
              }
              side="bottom"
              align="center"
              delay={300}
            >
              <button
                style={{ border: '1px solid' }}
                type="button"
                disabled={disabled || readOnly || isLoading || isFetchingAll || removableMarkCount === 0}
                onClick={confirmRemove}
                aria-label={
                  removableMarkCount > 0
                    ? `Quitar seleccionados (${removableMarkCount})`
                    : "Quitar seleccionados"
                }
                className={cn(
                  "w-7 h-7 p-0 rounded-full border border-soft flex items-center justify-center transition-all shadow-2xs",
                  disabled || readOnly || isLoading || isFetchingAll || removableMarkCount === 0
                    ? "bg-slate-50 text-slate-400 cursor-not-allowed"
                    : "bg-white text-slate-800 hover:bg-slate-100 hover:border-slate-400 active:scale-95 cursor-pointer"
                )}
              >
                <ChevronLeft size={14} strokeWidth={2} />
              </button>
            </UiTooltip>}
            <div className="w-px flex-1 bg-zinc-200/80 rounded-full" />
          </div>
        ) : (
          <div className="flex flex-col items-center justify-center gap-1.5 shrink-0 py-2">
            <div className="w-px flex-1 bg-zinc-200/80 rounded-full" />
            <div className="w-6 h-6 p-0 rounded-full bg-muted border border-soft flex items-center justify-center text-placeholder-color">
              <ChevronRight size={14} strokeWidth={2} />
            </div>
            <div className="w-px flex-1 bg-zinc-200/80 rounded-full" />
          </div>
        )}

        {/* ── Added Panel (Virtualizada) ──────────────────────────── */}
        <SelectorPanel
          label={addedLabel}
          count={filteredAdded.length}
          total={addedItems.length}
          minHeight={isCompact ? 'compact' : undefined}
          maxHeight={isCompact ? 'compact' : undefined}
          scrollable={false}
          className={cn(
            "p-1 flex flex-col h-full flex-1 min-h-0",
            addedPanelInvalid && "!border-red-500/70 ring-1 ring-red-500/30",
          )}
          hasItems={!emptyAdded}
          headerExtra={renderBulkActions(addedBulkActions, markedAddedIds)}
          headerRight={
            (showRemove || addedBulkActions?.length) && addedItems.length > 0 ? (
              transferMode === "confirm" ? (
                markedAddedIds.length > 0 ? (
                  <button
                    type="button"
                    disabled={disabled || readOnly}
                    onClick={clearAddedMarks}
                    className="text-placeholder-color font-normal hover:text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                  >
                    <SelectorActionLabel>Limpiar selección</SelectorActionLabel>
                  </button>
                ) : (
                  <button
                    type="button"
                    disabled={disabled || readOnly}
                    onClick={() => markAllAdded(filteredAdded.filter((item) => !item.disabled).map((it) => it.id))}
                    className="text-placeholder-color font-normal hover:text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                  >
                    <SelectorActionLabel>Seleccionar todos</SelectorActionLabel>
                  </button>
                )
              ) : (
                <button
                  type="button"
                  disabled={disabled || readOnly}
                  onClick={removeAllImmediate}
                  className="text-placeholder-color font-normal hover:text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                >
                  <SelectorActionLabel>Quitar todo</SelectorActionLabel>
                </button>
              )
            ) : undefined
          }
        >
          {emptyAdded ? (
            <div
              className="h-full w-full flex-1 min-h-0 text-center text-xs text-placeholder-color flex flex-col items-center justify-center gap-2 py-8"
            >
              {emptyIcon || <EmptyListIcon className="w-6 h-6 text-placeholder-color opacity-50" />}
              <span>
                {currentSearch ? `Sin resultados para "${currentSearch}"` : emptyAddedText}
              </span>
            </div>
          ) : (
            <VirtualizedList<ListSelectorItem>
              items={filteredAdded}
              minHeight={isCompact ? 'compact' : undefined}
              estimateSize={38}
              overscan={6}
              gap={3}
              scrollResetKey={currentSearch}

              renderItem={(item) => {
                const isItemDisabled = disabled || readOnly || Boolean(item.disabled);
                const isMarked = markedAddedSet.has(item.id);
                return (
                  <SelectorItemRow
                    key={item.id}
                    item={item}
                    marked={isMarked}
                    disabled={isItemDisabled}
                    readOnly={readOnly}
                    compactStatus
                    onClick={(e) => {
                      if (isItemDisabled) return;
                      if (transferMode === "confirm") {
                        toggleAddedItem(item.id, e.shiftKey);
                      } else {
                        removeItem(item.id);
                      }
                    }}
                    onDoubleClick={() => {
                      if (isItemDisabled) return;
                      if (transferMode === "confirm") {
                        transferAddedItem(item.id);
                      }
                    }}
                    secondaryAction={renderSelectedItemAction ? renderSelectedItemAction(item) : undefined}
                    menuActions={[
                      ...(renderItemMenuActions?.(item) ?? []),
                      ...(renderSelectedItemMenuActions?.(item) ?? []),
                    ]}
                    tooltipContent={renderItemTooltip?.(item)}
                    tooltipDelay={tooltipDelay}
                    action={
                      transferMode === "immediate" && (!transferPermissions || transferPermissions.remove(item.id)) ? (
                        <CrossIcon
                          className={cn(
                            "w-3 h-3 shrink-0 transition-colors",
                            isItemDisabled
                              ? "text-zinc-300/60"
                              : "text-zinc-400 group-hover:text-zinc-600"
                          )}
                        />
                      ) : undefined
                    }
                  />
                );
              }}
            />
          )}
        </SelectorPanel>
      </div>

      {/* Pagination Footer */}
      {pagination && (
        <div className="shrink-0 pt-1">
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

// Backward compatibility alias
export const DualSelection = ListDualSelector;
export default ListDualSelector;
