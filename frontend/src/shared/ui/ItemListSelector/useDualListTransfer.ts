import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import type { ListSelectorItem } from "./ListSelector";

export interface UseDualListTransferOptions {
  selectedIds: string[];
  onSelectionChange: (ids: string[]) => void;
  availableItems?: ListSelectorItem[];
  addedItems?: ListSelectorItem[];
  disabled?: boolean;
  readOnly?: boolean;
  isLoading?: boolean;
  onMarkedAddedIdsChange?: (ids: string[]) => void;
  onMarkedAvailableIdsChange?: (ids: string[]) => void;
}

export interface UseDualListTransferReturn {
  markedAvailableIds: string[];
  markedAddedIds: string[];
  toggleAvailableItem: (id: string, shiftKey?: boolean) => void;
  toggleAddedItem: (id: string, shiftKey?: boolean) => void;
  transferAvailableItem: (id: string) => void;
  transferAddedItem: (id: string) => void;
  confirmAdd: () => void;
  confirmRemove: () => void;
  clearMarkedItems: () => void;
  clearAvailableMarks: () => void;
  clearAddedMarks: () => void;
  markAllAvailable: (candidateIds?: string[]) => void;
  markAllAdded: (candidateIds?: string[]) => void;
  hasPendingMarks: boolean;
}

export function useDualListTransfer({
  selectedIds,
  onSelectionChange,
  availableItems = [],
  addedItems = [],
  disabled = false,
  readOnly = false,
  isLoading = false,
  onMarkedAddedIdsChange,
  onMarkedAvailableIdsChange,
}: UseDualListTransferOptions): UseDualListTransferReturn {
  const [markedAvailableIds, setMarkedAvailableIds] = useState<string[]>([]);
  const [markedAddedIds, setMarkedAddedIds] = useState<string[]>([]);

  const onMarkedAddedIdsChangeRef = useRef(onMarkedAddedIdsChange);
  onMarkedAddedIdsChangeRef.current = onMarkedAddedIdsChange;

  const onMarkedAvailableIdsChangeRef = useRef(onMarkedAvailableIdsChange);
  onMarkedAvailableIdsChangeRef.current = onMarkedAvailableIdsChange;

  const isBlocked = disabled || readOnly || isLoading;

  // Refs de ancla: una por columna. Se usan IDs, no índices.
  const availableAnchorRef = useRef<string | null>(null);
  const addedAnchorRef = useRef<string | null>(null);

  // Utilidad pura de rango sobre el array ordenado/filtrado visible de cada columna
  function calcRangeIds(
    items: ListSelectorItem[],
    fromId: string,
    toId: string,
  ): string[] {
    const fromIdx = items.findIndex((it) => it.id === fromId);
    const toIdx = items.findIndex((it) => it.id === toId);
    if (fromIdx < 0 || toIdx < 0) return [];
    const lo = Math.min(fromIdx, toIdx);
    const hi = Math.max(fromIdx, toIdx);
    return items.slice(lo, hi + 1).filter((it) => !it.disabled).map((it) => it.id);
  }

  // Notificar cambios de markedAddedIds
  const updateMarkedAdded = useCallback((updater: (prev: string[]) => string[]) => {
    setMarkedAddedIds((prev) => {
      const next = updater(prev);
      if (next !== prev && (next.length !== prev.length || next.some((id, i) => id !== prev[i]))) {
        onMarkedAddedIdsChangeRef.current?.(next);
      }
      return next;
    });
  }, []);

  // Notificar cambios de markedAvailableIds
  const updateMarkedAvailable = useCallback((updater: (prev: string[]) => string[]) => {
    setMarkedAvailableIds((prev) => {
      const next = updater(prev);
      if (next !== prev && (next.length !== prev.length || next.some((id, i) => id !== prev[i]))) {
        onMarkedAvailableIdsChangeRef.current?.(next);
      }
      return next;
    });
  }, []);

  // Descartar marcas que hayan quedado inválidas cuando cambie selectedIds
  useEffect(() => {
    const selectedSet = new Set(selectedIds);

    // Los disponibles marcados que ya fueron incorporados a selectedIds deben descartarse
    updateMarkedAvailable((prev) => {
      const filtered = prev.filter((id) => !selectedSet.has(id));
      return filtered.length === prev.length ? prev : filtered;
    });

    // Los agregados marcados que ya no están en selectedIds deben descartarse
    updateMarkedAdded((prev) => {
      const filtered = prev.filter((id) => selectedSet.has(id));
      return filtered.length === prev.length ? prev : filtered;
    });

    // Invalidar anclas si el ítem cambió de columna
    if (availableAnchorRef.current && selectedSet.has(availableAnchorRef.current)) {
      availableAnchorRef.current = null;
    }
    if (addedAnchorRef.current && !selectedSet.has(addedAnchorRef.current)) {
      addedAnchorRef.current = null;
    }
  }, [selectedIds, updateMarkedAdded, updateMarkedAvailable]);

  // Mapa rápido de items agregados para verificar si están bloqueados por Worker o deshabilitados
  const addedItemMap = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    for (const it of addedItems) {
      map.set(it.id, it);
    }
    return map;
  }, [addedItems]);

  const availableItemMap = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    for (const it of availableItems) {
      map.set(it.id, it);
    }
    return map;
  }, [availableItems]);

  // Toggle de un ítem en disponibles — con soporte de selección de rango (Shift+click)
  const toggleAvailableItem = useCallback((id: string, shiftKey?: boolean) => {
    if (isBlocked) return;
    const item = availableItemMap.get(id);
    if (item?.disabled) return;

    if (shiftKey && availableAnchorRef.current !== null) {
      const rangeIds = calcRangeIds(availableItems, availableAnchorRef.current, id);
      if (rangeIds.length > 0) {
        updateMarkedAvailable((prev) => Array.from(new Set([...prev, ...rangeIds])));
        // El ancla NO cambia: permite ampliar el rango con otro Shift+click
        return;
      }
    }

    // Click normal: toggle + actualizar ancla
    updateMarkedAvailable((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]
    );
    availableAnchorRef.current = id;
  }, [availableItems, availableItemMap, isBlocked, updateMarkedAvailable]);

  // Toggle de un ítem en agregados — con soporte de selección de rango (Shift+click)
  // Los items bloqueados por Worker o deshabilitados no pueden marcarse para quitar
  const toggleAddedItem = useCallback((id: string, shiftKey?: boolean) => {
    if (isBlocked) return;
    const item = addedItemMap.get(id);
    if (item?.disabled) return;

    if (shiftKey && addedAnchorRef.current !== null) {
      const rangeIds = calcRangeIds(addedItems, addedAnchorRef.current, id)
        .filter((rid) => !addedItemMap.get(rid)?.disabled);
      if (rangeIds.length > 0) {
        updateMarkedAdded((prev) => Array.from(new Set([...prev, ...rangeIds])));
        return;
      }
    }

    // Click normal: toggle + actualizar ancla
    updateMarkedAdded((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]
    );
    addedAnchorRef.current = id;
  }, [addedItems, addedItemMap, isBlocked, updateMarkedAdded]);

  // Transferir un ítem disponible individual de inmediato (ej. por doble click)
  const transferAvailableItem = useCallback((id: string) => {
    if (isBlocked) return;
    const item = availableItemMap.get(id);
    if (item?.disabled) return;
    if (selectedIds.includes(id)) return;

    onSelectionChange([...selectedIds, id]);
    updateMarkedAvailable((prev) => prev.filter((x) => x !== id));
    if (availableAnchorRef.current === id) {
      availableAnchorRef.current = null;
    }
  }, [availableItemMap, isBlocked, onSelectionChange, selectedIds, updateMarkedAvailable]);

  // Transferir un ítem agregado individual de inmediato (ej. por doble click)
  const transferAddedItem = useCallback((id: string) => {
    if (isBlocked) return;
    const item = addedItemMap.get(id);
    if (item?.disabled) return;
    if (!selectedIds.includes(id)) return;

    onSelectionChange(selectedIds.filter((x) => x !== id));
    updateMarkedAdded((prev) => prev.filter((x) => x !== id));
    if (addedAnchorRef.current === id) {
      addedAnchorRef.current = null;
    }
  }, [addedItemMap, isBlocked, onSelectionChange, selectedIds, updateMarkedAdded]);

  // Confirmar adición: unir selectedIds con markedAvailableIds sin duplicados
  const confirmAdd = useCallback(() => {
    if (isBlocked) return;
    if (markedAvailableIds.length === 0) return;

    const selectedSet = new Set(selectedIds);
    const toAdd = markedAvailableIds.filter((id) => !selectedSet.has(id));
    if (toAdd.length === 0) {
      updateMarkedAvailable(() => []);
      return;
    }

    const nextSelected = Array.from(new Set([...selectedIds, ...toAdd]));
    onSelectionChange(nextSelected);
    // Limpiar marcas y ancla de la columna transferida
    updateMarkedAvailable(() => []);
    availableAnchorRef.current = null;
  }, [isBlocked, markedAvailableIds, onSelectionChange, selectedIds, updateMarkedAvailable]);

  // Confirmar remoción: aplicar diferencia de selectedIds menos markedAddedIds
  const confirmRemove = useCallback(() => {
    if (isBlocked) return;
    if (markedAddedIds.length === 0) return;

    // Los bloqueados por Worker no pueden quitarse
    const removeSet = new Set(
      markedAddedIds.filter((id) => !addedItemMap.get(id)?.disabled)
    );
    if (removeSet.size === 0) {
      updateMarkedAdded(() => []);
      return;
    }

    const nextSelected = selectedIds.filter((id) => !removeSet.has(id));
    onSelectionChange(nextSelected);
    // Limpiar marcas y ancla de la columna transferida
    updateMarkedAdded(() => []);
    addedAnchorRef.current = null;
  }, [addedItemMap, isBlocked, markedAddedIds, onSelectionChange, selectedIds, updateMarkedAdded]);

  // Limpiar todas las marcas de ambas columnas
  const clearMarkedItems = useCallback(() => {
    updateMarkedAvailable(() => []);
    updateMarkedAdded(() => []);
    availableAnchorRef.current = null;
    addedAnchorRef.current = null;
  }, [updateMarkedAdded, updateMarkedAvailable]);

  const clearAvailableMarks = useCallback(() => {
    updateMarkedAvailable(() => []);
    availableAnchorRef.current = null;
  }, [updateMarkedAvailable]);

  const clearAddedMarks = useCallback(() => {
    updateMarkedAdded(() => []);
    addedAnchorRef.current = null;
  }, [updateMarkedAdded]);

  // Marcar todos los disponibles válidos
  const markAllAvailable = useCallback((candidateIds?: string[]) => {
    if (isBlocked) return;
    const selectedSet = new Set(selectedIds);
    let idsToMark: string[] = [];

    if (candidateIds && candidateIds.length > 0) {
      idsToMark = candidateIds.filter((id) => !selectedSet.has(id));
    } else {
      idsToMark = availableItems
        .filter((it) => !it.disabled && !selectedSet.has(it.id))
        .map((it) => it.id);
    }

    updateMarkedAvailable((prev) => Array.from(new Set([...prev, ...idsToMark])));
  }, [availableItems, isBlocked, selectedIds, updateMarkedAvailable]);

  // Marcar todos los agregados válidos (no bloqueados por Worker)
  const markAllAdded = useCallback((candidateIds?: string[]) => {
    if (isBlocked) return;
    let idsToMark: string[] = [];

    if (candidateIds && candidateIds.length > 0) {
      idsToMark = candidateIds.filter((id) => !addedItemMap.get(id)?.disabled);
    } else {
      idsToMark = addedItems
        .filter((it) => !it.disabled)
        .map((it) => it.id);
    }

    updateMarkedAdded((prev) => Array.from(new Set([...prev, ...idsToMark])));
  }, [addedItemMap, addedItems, isBlocked, updateMarkedAdded]);

  const hasPendingMarks = markedAvailableIds.length > 0 || markedAddedIds.length > 0;

  return {
    markedAvailableIds,
    markedAddedIds,
    toggleAvailableItem,
    toggleAddedItem,
    transferAvailableItem,
    transferAddedItem,
    confirmAdd,
    confirmRemove,
    clearMarkedItems,
    clearAvailableMarks,
    clearAddedMarks,
    markAllAvailable,
    markAllAdded,
    hasPendingMarks,
  };
}
