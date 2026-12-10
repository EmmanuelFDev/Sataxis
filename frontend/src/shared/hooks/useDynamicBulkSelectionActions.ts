import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type {
  SelectionActionOption,
  BulkActionDefinition,
} from '@/shared/ui/SelectionActions';
import { resolveEligibleBulkActions } from '@/shared/ui/SelectionActions';

export interface UseDynamicBulkSelectionActionsOptions<T, TId extends string | number = string | number> {
  /** Colección completa de elementos presentes en la vista actual */
  items: T[];
  /** IDs de los elementos actualmente seleccionados */
  selectedIds: TId[];
  /** Definiciones de acciones masivas candidatas con sus predicados de elegibilidad */
  actions: readonly BulkActionDefinition<T, TId>[];
  /** Extractor del identificador de cada elemento */
  getRowId?: (item: T) => TId;
  /** Estado inicial de visibilidad de las casillas de selección */
  initialActive?: boolean;
  /** Callback opcional ejecutado al desactivar la selección múltiple */
  onClearSelection?: () => void;
}

/**
 * Hook reutilizable que gestiona el estado de activación de selección múltiple (toggle)
 * y calcula dinámicamente las acciones masivas disponibles para el 100% de los elementos
 * seleccionados (intersección estricta).
 */
export function useDynamicBulkSelectionActions<T, TId extends string | number = string | number>({
  items,
  selectedIds,
  actions,
  getRowId,
  initialActive = false,
  onClearSelection,
}: UseDynamicBulkSelectionActionsOptions<T, TId>) {
  const [isMultiSelectActive, setIsMultiSelectActive] = useState(initialActive);

  const toggleMultiSelect = useCallback((nextState?: boolean) => {
    setIsMultiSelectActive((prev) => {
      const next = typeof nextState === 'boolean' ? nextState : !prev;
      if (!next && onClearSelection) {
        onClearSelection();
      }
      return next;
    });
  }, [onClearSelection]);

  const resolveItemId = useCallback(
    (item: T): TId => {
      if (getRowId) {
        return getRowId(item);
      }
      return (item as unknown as { id: TId }).id;
    },
    [getRowId]
  );

  // Conserva únicamente snapshots de filas seleccionadas mientras esta instancia
  // de la pantalla siga montada. Esto permite cambiar filtros o páginas sin
  // depender de que la fila continúe en la colección visible.
  const selectedItemCacheRef = useRef<Map<string, T>>(new Map());
  const selectedIdKeys = useMemo(() => selectedIds.map(String), [selectedIds]);
  const selectedIdSet = useMemo(() => new Set(selectedIdKeys), [selectedIdKeys]);

  const visibleSelectedItemsById = useMemo(() => {
    if (!isMultiSelectActive || selectedIds.length === 0) return new Map<string, T>();

    const visibleItems = new Map<string, T>();
    items.forEach((item) => {
      const itemId = String(resolveItemId(item));
      if (selectedIdSet.has(itemId)) {
        visibleItems.set(itemId, item);
      }
    });
    return visibleItems;
  }, [items, selectedIds.length, isMultiSelectActive, resolveItemId, selectedIdSet]);

  useEffect(() => {
    const cache = selectedItemCacheRef.current;
    if (!isMultiSelectActive || selectedIds.length === 0) {
      cache.clear();
      return;
    }

    cache.forEach((_item, itemId) => {
      if (!selectedIdSet.has(itemId)) {
        cache.delete(itemId);
      }
    });
    visibleSelectedItemsById.forEach((item, itemId) => cache.set(itemId, item));
  }, [isMultiSelectActive, selectedIds.length, selectedIdSet, visibleSelectedItemsById]);

  const selectedItems = useMemo(() => {
    if (!isMultiSelectActive || selectedIds.length === 0) return [];

    const cache = selectedItemCacheRef.current;
    return selectedIdKeys
      .map((itemId) => visibleSelectedItemsById.get(itemId) ?? cache.get(itemId))
      .filter((item): item is T => item !== undefined);
  }, [selectedIds.length, selectedIdKeys, isMultiSelectActive, visibleSelectedItemsById]);

  const selectionActions = useMemo<SelectionActionOption[]>(() => {
    if (
      !isMultiSelectActive
      || selectedItems.length === 0
      || selectedItems.length !== selectedIds.length
    ) return [];
    return resolveEligibleBulkActions(selectedItems, selectedIds, actions);
  }, [selectedItems, selectedIds, actions, isMultiSelectActive]);

  return {
    isMultiSelectActive,
    setIsMultiSelectActive,
    toggleMultiSelect,
    selectedItems,
    selectionActions,
    hasEligibleActions: selectionActions.length > 0,
    selectedCount: selectedItems.length,
  };
}
