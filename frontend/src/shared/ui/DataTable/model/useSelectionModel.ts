import { useCallback, useMemo, useRef } from 'react';
import { useTableSelectionStore } from '../../TableSelection';

export interface UseSelectionModelParams<T> {
  selected?: T | null;
  onRowClick?: (row: T) => void;
  onRowDoubleClick?: (row: T) => void;
  getRowId: (row: T) => string | number;
}

export interface SelectionModel<T> {
  selectedId: string | number | null;
  isSelected: (rowId: string | number) => boolean;
  handleRowClick: (item: T, e: React.MouseEvent) => void;
  handleRowDoubleClick: (item: T) => void;
}

export function useSelectionModel<T>({
  selected,
  onRowClick,
  onRowDoubleClick,
  getRowId,
}: UseSelectionModelParams<T>): SelectionModel<T> {
  const selectionStore = useTableSelectionStore();
  const selectionStoreRef = useRef(selectionStore);
  selectionStoreRef.current = selectionStore;

  const selectedId = useMemo(() => {
    return selected ? getRowId(selected) : null;
  }, [selected, getRowId]);

  const isSelected = useCallback(
    (rowId: string | number): boolean => {
      return selectedId !== null && selectedId !== undefined && selectedId === rowId;
    },
    [selectedId]
  );

  const handleRowClick = useCallback(
    (item: T, e: React.MouseEvent) => {
      const currentSelection = selectionStoreRef.current.getSnapshot();
      const rowId = getRowId(item);

      if (e.shiftKey && currentSelection.enabled) {
        currentSelection.toggleSelect(rowId, { isShift: true, mode: 'replace' });
        return;
      }

      if (currentSelection.enabled) {
        currentSelection.setAnchorId(rowId);
      }

      onRowClick?.(item);
    },
    [getRowId, onRowClick]
  );

  const handleRowDoubleClick = useCallback(
    (item: T) => {
      onRowDoubleClick?.(item);
    },
    [onRowDoubleClick]
  );

  return useMemo(
    () => ({
      selectedId,
      isSelected,
      handleRowClick,
      handleRowDoubleClick,
    }),
    [selectedId, isSelected, handleRowClick, handleRowDoubleClick]
  );
}
