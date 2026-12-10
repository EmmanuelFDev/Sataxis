import {
  createContext,
  useCallback,
  useContext,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  useSyncExternalStore,
  type ReactNode,
} from 'react';

export type ToggleSelectOptions = {
  isShift?: boolean;
  mode?: 'accumulate' | 'replace';
};

export interface TableSelectionContextType<T = any> {
  /** Indica si la selección múltiple está habilitada */
  enabled: boolean;
  /** Array de IDs seleccionados */
  selectedIds: (string | number)[];
  /** Set de IDs seleccionados para búsquedas O(1) */
  selectedSet: Set<string | number>;
  /** Elementos completos seleccionados */
  selectedItems: T[];
  /** Cantidad de elementos seleccionados */
  selectedCount: number;
  /** Indica si todos los elementos visibles están seleccionados */
  isAllSelected: boolean;
  /** Indica si al menos un elemento visible está seleccionado (para estado indeterminado) */
  isSomeSelected: boolean;
  /** Indica si existe al menos una fila elegible para seleccionar en la página actual */
  hasSelectableRows: boolean;
  /** Comprueba si un ID está seleccionado */
  isSelected: (id: string | number) => boolean;
  /** Alterna la selección de un ID, con soporte de selección por rango (acumulativo o reemplazo) */
  toggleSelect: (id: string | number, optionsOrShift?: boolean | ToggleSelectOptions) => void;
  /** Selecciona todos los elementos visibles actuales (acumulativo con otras páginas) */
  selectAll: () => void;
  /** Deselecciona los elementos visibles de la página actual */
  deselectCurrentPage: () => void;
  /** Limpia toda la selección global */
  clearSelection: () => void;
  /** Establece directamente los IDs seleccionados */
  setSelectedIds: (ids: (string | number)[] | ((prev: (string | number)[]) => (string | number)[])) => void;
  /** Establece el punto de anclaje para selección por rango (ej. al hacer click normal en una fila) */
  setAnchorId: (id: string | number | null) => void;
  /** Predicado opcional para verificar si una fila es elegible para ser seleccionada */
  isRowSelectable?: (item: T) => boolean;
  /** Función opcional para obtener el motivo por el cual una fila no es elegible */
  getRowSelectableReason?: (item: T) => string | undefined;
}

const EMPTY_IDS: (string | number)[] = [];
const EMPTY_SET = new Set<string | number>();
const EMPTY_ITEMS: any[] = [];

const DEFAULT_SELECTION_CONTEXT: TableSelectionContextType<any> = {
  enabled: false,
  selectedIds: EMPTY_IDS,
  selectedSet: EMPTY_SET,
  selectedItems: EMPTY_ITEMS,
  selectedCount: 0,
  isAllSelected: false,
  isSomeSelected: false,
  hasSelectableRows: false,
  isSelected: () => false,
  toggleSelect: () => { },
  selectAll: () => { },
  deselectCurrentPage: () => { },
  clearSelection: () => { },
  setSelectedIds: () => { },
  setAnchorId: () => { },
};

interface TableSelectionStore<T> {
  getSnapshot: () => TableSelectionContextType<T>;
  subscribe: (listener: () => void) => () => void;
  prepareSnapshot: (snapshot: TableSelectionContextType<T>) => void;
  flush: () => void;
}

function createTableSelectionStore<T>(
  initialSnapshot: TableSelectionContextType<T>,
): TableSelectionStore<T> {
  let snapshot = initialSnapshot;
  let hasPendingNotification = false;
  const listeners = new Set<() => void>();

  return {
    getSnapshot: () => snapshot,
    subscribe: (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    prepareSnapshot: (nextSnapshot) => {
      if (snapshot === nextSnapshot) return;
      snapshot = nextSnapshot;
      hasPendingNotification = true;
    },
    flush: () => {
      if (!hasPendingNotification) return;
      hasPendingNotification = false;
      listeners.forEach((listener) => listener());
    },
  };
}

const DEFAULT_SELECTION_STORE = createTableSelectionStore(DEFAULT_SELECTION_CONTEXT);
const TableSelectionStoreContext = createContext<TableSelectionStore<any>>(DEFAULT_SELECTION_STORE);

export const TableSelectionContext = createContext<TableSelectionContextType<any>>(DEFAULT_SELECTION_CONTEXT);

export function useTableSelection<T = any>(): TableSelectionContextType<T> {
  return useContext(TableSelectionContext);
}

export function useTableSelectionStore<T = any>(): TableSelectionStore<T> {
  return useContext(TableSelectionStoreContext);
}

/**
 * Suscribe un consumidor únicamente al fragmento de selección que necesita.
 * `useSyncExternalStore` evita repintar todas las casillas cuando cambia un solo ID.
 */
export function useTableSelectionSelector<T, TResult>(
  selector: (snapshot: TableSelectionContextType<T>) => TResult,
): TResult {
  const store = useTableSelectionStore<T>();
  const getSelectedSnapshot = useCallback(
    () => selector(store.getSnapshot()),
    [selector, store],
  );

  return useSyncExternalStore(
    store.subscribe,
    getSelectedSnapshot,
    getSelectedSnapshot,
  );
}

export interface TableSelectionProviderProps<T> {
  children: ReactNode;
  /** Lista de elementos visibles actuales en la tabla */
  items?: T[];
  /** Función para obtener el identificador único de un elemento */
  getItemId?: (item: T) => string | number;
  /** Función pura para obtener hijos en estructuras jerárquicas */
  getChildren?: (item: T) => readonly T[] | undefined;
  /** Habilita la selección múltiple (por defecto false) */
  enabled?: boolean;
  /** IDs seleccionados (controlado) */
  selectedIds?: (string | number)[];
  /** IDs seleccionados iniciales (no controlado) */
  defaultSelectedIds?: (string | number)[];
  /** Callback al cambiar la selección */
  onSelectedIdsChange?: (ids: (string | number)[]) => void;
  /**
   * Comportamiento de la selección múltiple con Shift:
   * - 'smart-replace': La selección por rango con Shift reemplaza la selección por el grupo actual.
   * - 'accumulative': La selección por rango acumula elementos con los de otras páginas.
   * @default 'smart-replace'
   */
  selectionBehavior?: 'smart-replace' | 'accumulative';
  /** Predicado para determinar si una fila puede ser seleccionada */
  isRowSelectable?: (item: T) => boolean;
  /** Mensaje explicativo cuando una fila no es seleccionable (para tooltip) */
  getRowSelectableReason?: (item: T) => string | undefined;
}

function extractAllItemIds<T>(
  items: T[],
  getItemId: (item: T) => string | number
): (string | number)[] {
  return items.map((item) => getItemId(item));
}

export function TableSelectionProvider<T>({
  children,
  items = EMPTY_ITEMS,
  getItemId = (item: any) => item?.id,
  getChildren,
  enabled = false,
  selectedIds: controlledSelectedIds,
  defaultSelectedIds,
  onSelectedIdsChange,
  selectionBehavior = 'smart-replace',
  isRowSelectable,
  getRowSelectableReason,
}: TableSelectionProviderProps<T>) {
  const [internalSelectedIds, setInternalSelectedIds] = useState<(string | number)[]>(
    () => defaultSelectedIds ?? EMPTY_IDS
  );

  const effectiveSelectedIds = useMemo(() => {
    return controlledSelectedIds !== undefined ? controlledSelectedIds : internalSelectedIds;
  }, [controlledSelectedIds, internalSelectedIds]);

  const isEffectiveEnabled = Boolean(enabled);

  const selectedSet = useMemo(() => {
    if (!isEffectiveEnabled || effectiveSelectedIds.length === 0) return EMPTY_SET;
    return new Set<string | number>(effectiveSelectedIds);
  }, [isEffectiveEnabled, effectiveSelectedIds]);

  const allCurrentPageIds = useMemo(
    () => extractAllItemIds(items, getItemId),
    [items, getItemId]
  );

  const selectableCurrentPageIds = useMemo(() => {
    if (!isRowSelectable) return allCurrentPageIds;
    return items
      .filter((item) => (isRowSelectable ? isRowSelectable(item) : true))
      .map((item) => getItemId(item));
  }, [items, allCurrentPageIds, getItemId, isRowSelectable]);

  const selectableIdSet = useMemo(() => {
    return new Set<string | number>(selectableCurrentPageIds);
  }, [selectableCurrentPageIds]);

  const idIndexMap = useMemo(() => {
    const map = new Map<string | number, number>();
    for (let i = 0; i < allCurrentPageIds.length; i++) {
      map.set(allCurrentPageIds[i], i);
    }
    return map;
  }, [allCurrentPageIds]);

  const lastCheckedIdRef = useRef<string | number | null>(null);
  const lastCheckedStateRef = useRef<boolean>(true);

  const setAnchorId = useCallback((id: string | number | null) => {
    if (!enabled) return;
    lastCheckedIdRef.current = id;
    if (id !== null) {
      lastCheckedStateRef.current = true;
    }
  }, [enabled]);

  const updateSelectedIds = useCallback(
    (updater: (string | number)[] | ((prev: (string | number)[]) => (string | number)[])) => {
      const nextIds = typeof updater === 'function' ? updater(effectiveSelectedIds) : updater;
      if (controlledSelectedIds === undefined) {
        setInternalSelectedIds(nextIds);
      }
      onSelectedIdsChange?.(nextIds);
    },
    [controlledSelectedIds, effectiveSelectedIds, onSelectedIdsChange]
  );

  const isSelected = useCallback(
    (id: string | number) => {
      return selectedSet.has(id);
    },
    [selectedSet]
  );

  const toggleSelect = useCallback(
    (id: string | number, optionsOrShift?: boolean | ToggleSelectOptions) => {
      if (!enabled) return;
      if (isRowSelectable && !selectableIdSet.has(id)) return;
      const isShift = typeof optionsOrShift === 'boolean' ? optionsOrShift : Boolean(optionsOrShift?.isShift);
      const effectiveMode =
        (typeof optionsOrShift === 'object' && optionsOrShift?.mode) ||
        (selectionBehavior === 'accumulative' ? 'accumulate' : 'replace');

      // Si se presionó Shift y existe un punto de anclaje en la página actual
      if (
        isShift &&
        lastCheckedIdRef.current !== null &&
        idIndexMap.has(lastCheckedIdRef.current) &&
        idIndexMap.has(id)
      ) {
        const fromIndex = idIndexMap.get(lastCheckedIdRef.current)!;
        const toIndex = idIndexMap.get(id)!;
        const startIndex = Math.min(fromIndex, toIndex);
        const endIndex = Math.max(fromIndex, toIndex);
        const rangeIds = allCurrentPageIds
          .slice(startIndex, endIndex + 1)
          .filter((rangeId) => (isRowSelectable ? selectableIdSet.has(rangeId) : true));
        const isDeselection = !lastCheckedStateRef.current;

        if (isDeselection) {
          // Deselección por rango: Remueve los elementos del rango de la selección actual
          const rangeSet = new Set(rangeIds);
          updateSelectedIds((prev) => prev.filter((prevId) => !rangeSet.has(prevId)));
          lastCheckedIdRef.current = id;
          return;
        }

        // Selección por rango
        if (effectiveMode === 'accumulate') {
          updateSelectedIds((prev) => {
            const next = new Set(prev);
            for (let i = 0; i < rangeIds.length; i++) {
              next.add(rangeIds[i]);
            }
            return Array.from(next);
          });
          lastCheckedIdRef.current = id;
        } else {
          updateSelectedIds(rangeIds);
        }
        return;
      }

      // Si se presionó Shift sin anclaje previo
      if (isShift && (lastCheckedIdRef.current === null || !idIndexMap.has(lastCheckedIdRef.current))) {
        lastCheckedIdRef.current = id;
        lastCheckedStateRef.current = true;
        if (effectiveMode === 'accumulate') {
          updateSelectedIds((prev) => Array.from(new Set([...prev, id])));
        } else {
          updateSelectedIds([id]);
        }
        return;
      }

      // Selección/Deselección individual estándar (Checkbox individual o clic sin shift)
      const isCurrentlySelected = selectedSet.has(id);
      lastCheckedIdRef.current = id;
      lastCheckedStateRef.current = !isCurrentlySelected;

      updateSelectedIds((prev) => {
        const next = new Set(prev);
        if (isCurrentlySelected) {
          next.delete(id);
        } else {
          next.add(id);
        }
        return Array.from(next);
      });
    },
    [enabled, isRowSelectable, selectableIdSet, idIndexMap, allCurrentPageIds, selectionBehavior, selectedSet, updateSelectedIds]
  );

  const selectAll = useCallback(() => {
    if (!enabled || selectableCurrentPageIds.length === 0) return;
    updateSelectedIds((prev) => Array.from(new Set([...prev, ...selectableCurrentPageIds])));
  }, [enabled, selectableCurrentPageIds, updateSelectedIds]);

  const deselectCurrentPage = useCallback(() => {
    if (!enabled || selectableCurrentPageIds.length === 0) return;
    const currentIdsSet = new Set(selectableCurrentPageIds);
    updateSelectedIds((prev) => prev.filter((id) => !currentIdsSet.has(id)));
  }, [enabled, selectableCurrentPageIds, updateSelectedIds]);

  const clearSelection = useCallback(() => {
    lastCheckedIdRef.current = null;
    updateSelectedIds(EMPTY_IDS);
  }, [updateSelectedIds]);

  const selectedItems = useMemo(() => {
    if (effectiveSelectedIds.length === 0) return EMPTY_ITEMS;
    const set = selectedSet;
    const result: T[] = [];
    function collect(list: T[]) {
      for (const item of list) {
        if (!item) continue;
        if (set.has(getItemId(item))) {
          result.push(item);
        }
        const children = getChildren ? getChildren(item) : undefined;
        if (Array.isArray(children)) {
          collect(children as T[]);
        }
      }
    }
    collect(items);
    return result;
  }, [effectiveSelectedIds, selectedSet, items, getItemId, getChildren]);

  const selectedCount = effectiveSelectedIds.length;

  const hasSelectableRows = selectableCurrentPageIds.length > 0;

  const isAllSelected = useMemo(() => {
    if (!hasSelectableRows) return false;
    return selectableCurrentPageIds.every((id) => selectedSet.has(id));
  }, [hasSelectableRows, selectableCurrentPageIds, selectedSet]);

  const isSomeSelected = useMemo(() => {
    if (!hasSelectableRows) return false;
    return selectableCurrentPageIds.some((id) => selectedSet.has(id)) && !isAllSelected;
  }, [hasSelectableRows, selectableCurrentPageIds, selectedSet, isAllSelected]);

  const setSelectedIds = useCallback(
    (ids: (string | number)[] | ((prev: (string | number)[]) => (string | number)[])) => {
      updateSelectedIds(ids);
    },
    [updateSelectedIds]
  );

  const contextValue = useMemo<TableSelectionContextType<T>>(() => {
    return {
      enabled: isEffectiveEnabled,
      selectedIds: effectiveSelectedIds,
      selectedSet,
      selectedItems,
      selectedCount,
      isAllSelected,
      isSomeSelected,
      hasSelectableRows,
      isSelected,
      toggleSelect,
      selectAll,
      deselectCurrentPage,
      clearSelection,
      setSelectedIds,
      setAnchorId,
      isRowSelectable,
      getRowSelectableReason,
    };
  }, [
    isEffectiveEnabled,
    effectiveSelectedIds,
    selectedSet,
    selectedItems,
    selectedCount,
    isAllSelected,
    isSomeSelected,
    hasSelectableRows,
    isSelected,
    toggleSelect,
    selectAll,
    deselectCurrentPage,
    clearSelection,
    setSelectedIds,
    setAnchorId,
    isRowSelectable,
    getRowSelectableReason,
  ]);

  const selectionStoreRef = useRef<TableSelectionStore<T> | null>(null);
  if (selectionStoreRef.current === null) {
    selectionStoreRef.current = createTableSelectionStore(contextValue);
  }
  const selectionStore = selectionStoreRef.current;
  selectionStore.prepareSnapshot(contextValue);

  useLayoutEffect(() => {
    selectionStore.flush();
  }, [contextValue, selectionStore]);

  return (
    <TableSelectionStoreContext.Provider value={selectionStore}>
      <TableSelectionContext.Provider value={contextValue}>
        {children}
      </TableSelectionContext.Provider>
    </TableSelectionStoreContext.Provider>
  );
}
