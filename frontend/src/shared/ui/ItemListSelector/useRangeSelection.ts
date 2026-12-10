import { useCallback, useRef } from 'react';

interface UseRangeSelectionOptions {
  orderedIds: readonly string[];
  selectedIds: readonly string[];
  onSelectionChange: (ids: string[]) => void;
  isItemDisabled?: (id: string, selection: readonly string[]) => boolean;
  disabled?: boolean;
  maxSelections?: number;
}

/**
 * Selección canónica de listados: un clic alterna un elemento y Shift+clic
 * incorpora el rango visible desde la última selección ordinaria.
 *
 * La validación se evalúa contra la selección acumulada para que un rango no
 * pueda eludir restricciones que dependen de los elementos ya incorporados.
 */
export function useRangeSelection({
  orderedIds,
  selectedIds,
  onSelectionChange,
  isItemDisabled,
  disabled = false,
  maxSelections,
}: UseRangeSelectionOptions) {
  const anchorIdRef = useRef<string | null>(null);

  return useCallback((id: string, shiftKey = false) => {
    if (disabled || isItemDisabled?.(id, selectedIds)) return;

    if (maxSelections === 1) {
      if (selectedIds.includes(id)) {
        onSelectionChange([]);
        anchorIdRef.current = null;
      } else {
        onSelectionChange([id]);
        anchorIdRef.current = id;
      }
      return;
    }

    const anchorIndex = anchorIdRef.current === null
      ? -1
      : orderedIds.indexOf(anchorIdRef.current);
    const targetIndex = orderedIds.indexOf(id);

    if (shiftKey && anchorIndex >= 0 && targetIndex >= 0) {
      const startIndex = Math.min(anchorIndex, targetIndex);
      const endIndex = Math.max(anchorIndex, targetIndex);
      const nextSelection = [...selectedIds];

      for (const rangeId of orderedIds.slice(startIndex, endIndex + 1)) {
        if (nextSelection.includes(rangeId)) continue;
        if (maxSelections && nextSelection.length >= maxSelections) break;
        if (isItemDisabled?.(rangeId, nextSelection)) continue;
        nextSelection.push(rangeId);
      }

      onSelectionChange(nextSelection);
      anchorIdRef.current = id;
      return;
    }

    if (selectedIds.includes(id)) {
      onSelectionChange(selectedIds.filter(selectedId => selectedId !== id));
      if (anchorIdRef.current === id) anchorIdRef.current = null;
      return;
    }

    if (maxSelections && selectedIds.length >= maxSelections) return;
    onSelectionChange([...selectedIds, id]);
    anchorIdRef.current = id;
  }, [disabled, isItemDisabled, maxSelections, onSelectionChange, orderedIds, selectedIds]);
}
