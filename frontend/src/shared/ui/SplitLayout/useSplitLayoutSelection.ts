import { useCallback, useEffect, useMemo, useRef, type Dispatch, type MutableRefObject, type SetStateAction } from 'react';
import {
  useItemTreeSelection,
  useItemTreeKeyboardNavigation,
  flattenHierarchyNodes as flattenHierarchy,
  flattenVisibleHierarchyNodes as flattenVisibleHierarchy,
} from '@/shared/hooks/useItemTreeSelection';
import type { SplitLayoutManager } from './SplitLayout';
import type { SplitLayoutMode } from './SplitLayoutContext';

export { flattenHierarchy, flattenVisibleHierarchy };

export interface UseSplitLayoutSelectionOptions<T> {
  rows: T[];
  total: number;
  page: number;
  pageSize: number;
  onPageChange: (page: number, pageSize: number) => void;
  getRowId: (row: T) => string | number;
  getChildren?: (row: T) => readonly T[] | undefined;
  selectedItem: T | null;
  isNavigatedView: boolean;
  isExpanded: boolean;
  effectiveMode?: SplitLayoutMode;
  panelOpen: boolean;
  isCreating: boolean;
  enableItemNavigation?: boolean;
  loading?: boolean;
  manager?: SplitLayoutManager<T>;
  onSelect?: (item: T | null) => void;
  effectiveOnSelect: (item: T | null, meta?: { source?: 'keyboard' | 'click'; forceOpen?: boolean }) => void;
  onNavigateNext?: (item: T) => void | boolean | Promise<boolean | void>;
  onNavigatePrevious?: (item: T) => void | boolean | Promise<boolean | void>;
  beforeCloseRef: MutableRefObject<(() => Promise<boolean>) | null>;
  setPanelOpen: (open: boolean) => void;
  setIsNavigatedView: (nav: boolean) => void;
  enableMultiSelection?: boolean;
  selectedBatchIds?: (string | number)[];
  defaultSelectedBatchIds?: (string | number)[];
  onSelectedBatchIdsChange?: (ids: (string | number)[]) => void;
  /** Conjunto controlado de IDs expandidos (e.g. expandedRowIds de SplitLayout) */
  expandedRowIds?: ReadonlySet<string | number>;
  /** Callback al cambiar los IDs expandidos controlados */
  onExpandedRowIdsChange?: (ids: ReadonlySet<string | number>) => void;
}

export interface UseSplitLayoutSelectionResult<T> {
  expandedRows: Record<string, boolean>;
  setExpandedRows: Dispatch<SetStateAction<Record<string, boolean>>>;
  flattenedRows: T[];
  currentIndex: number;
  globalIndex: number;
  globalTotal: number;
  hasPrevious: boolean;
  hasNext: boolean;
  selectRow: (item: T | null) => void;
  handleNavigateNext: () => Promise<void>;
  handleNavigatePrevious: () => Promise<void>;
  collectAllUniqueKeys: (nodes: T[], key?: string) => string[];
  findSelectedUniqueKey: (nodes: T[], targetId: string | number) => string | null;
  isNavigatingCrossPage: boolean;
  selectedBatchIds: (string | number)[];
  selectedBatchSet: Set<string | number>;
  selectedBatchItems: T[];
  selectedBatchCount: number;
  isBatchSelected: (itemOrId: T | string | number) => boolean;
  toggleBatchSelect: (itemOrId: T | string | number) => void;
  selectBatchAll: () => void;
  clearBatchSelection: () => void;
  setSelectedBatchIds: (ids: (string | number)[] | ((prev: (string | number)[]) => (string | number)[])) => void;
  isAllBatchSelected: boolean;
  isSomeBatchSelected: boolean;
}

/**
 * Adaptador específico de SplitLayout que conecta el hook genérico `useItemTreeSelection`
 * con la paginación de servidor, el SplitLayoutManager y los paneles laterales.
 */
export function useSplitLayoutSelection<T>({
  rows,
  total,
  page,
  pageSize,
  onPageChange,
  getRowId,
  getChildren,
  selectedItem,
  isNavigatedView,
  isExpanded,
  effectiveMode = 'modal',
  panelOpen,
  isCreating,
  enableItemNavigation = true,
  loading = false,
  manager,
  onSelect,
  effectiveOnSelect,
  onNavigateNext,
  onNavigatePrevious,
  beforeCloseRef,
  setPanelOpen,
  setIsNavigatedView,
  expandedRowIds,
  onExpandedRowIdsChange,
}: UseSplitLayoutSelectionOptions<T>): UseSplitLayoutSelectionResult<T> {
  const isInlineSplit = effectiveMode === 'split' || effectiveMode === 'split-full';

  // 1. Capa Pura: Gestión de Selección y Jerarquías
  const selection = useItemTreeSelection<T>({
    items: rows,
    getItemId: getRowId,
    getChildren,
    selectedItem,
    onSelectedItemChange: (item) => {
      effectiveOnSelect(item, { source: 'keyboard', forceOpen: false });
    },
    traverseAllHierarchy: isNavigatedView,
    controlledExpandedIds: expandedRowIds,
    onControlledExpandedIdsChange: onExpandedRowIdsChange,
  });

  const {
    visibleItems: flattenedRows,
    selectedIndex: currentIndex,
    expandedKeys: expandedRows,
    setExpandedKeys: setExpandedRows,
    selectItem: selectRow,
    findUniqueKey: findSelectedUniqueKey,
    collectAllUniqueKeys,
  } = selection;

  const totalPages = Math.max(1, Math.ceil(total / pageSize));

  const globalIndex = useMemo(() => {
    if (currentIndex < 0) return -1;
    return (page - 1) * pageSize + currentIndex + 1;
  }, [page, pageSize, currentIndex]);

  const globalTotal = total > 0 ? total : flattenedRows.length;
  const hasPrevious = currentIndex > 0 || (currentIndex === -1 && flattenedRows.length > 0) || page > 1;
  const hasNext = (currentIndex >= 0 && currentIndex < flattenedRows.length - 1) || (currentIndex === -1 && flattenedRows.length > 0) || page < totalPages;

  // 2. Ref y estado para saltos de página pendientes
  const pendingPageNavRef = useRef<{
    targetPage: number;
    select: 'first' | 'last';
    fromRowIds: Set<string | number>;
  } | null>(null);

  useEffect(() => {
    if (!pendingPageNavRef.current) return;
    if (loading) return;
    if (page !== pendingPageNavRef.current.targetPage) return;

    if (!rows || rows.length === 0) {
      pendingPageNavRef.current = null;
      return;
    }

    const { fromRowIds, select } = pendingPageNavRef.current;
    const areRowsStale = rows.every((r) => fromRowIds.has(getRowId(r)));
    if (areRowsStale) return;

    pendingPageNavRef.current = null;

    const targetFlattened = getChildren
      ? flattenVisibleHierarchy(rows, undefined, expandedRows, getRowId, getChildren)
      : rows;
    const targetItem = select === 'last' ? targetFlattened[targetFlattened.length - 1] : targetFlattened[0];
    if (targetItem) {
      effectiveOnSelect(targetItem);
    }
  }, [rows, page, loading, getChildren, expandedRows, getRowId, effectiveOnSelect]);

  const handleNavigatePrevious = useCallback(async () => {
    if (!hasPrevious) return;
    if (beforeCloseRef.current) {
      const canChange = await beforeCloseRef.current();
      if (!canChange) return;
    }

    if (currentIndex > 0) {
      const prevItem = flattenedRows[currentIndex - 1];
      if (prevItem) {
        if (onNavigatePrevious) {
          await onNavigatePrevious(prevItem);
        } else {
          selectRow(prevItem);
          const isDrawerOrModal = effectiveMode === 'drawer' || effectiveMode === 'modal';
          if (isDrawerOrModal && !panelOpen) {
            if (manager?.setSelectedItem) {
              manager.setSelectedItem(prevItem);
            }
            if (onSelect) {
              onSelect(prevItem);
            }
          } else {
            effectiveOnSelect(prevItem);
          }
        }
      }
    } else if (currentIndex === -1 && flattenedRows.length > 0) {
      const lastItem = flattenedRows[flattenedRows.length - 1];
      if (lastItem) {
        effectiveOnSelect(lastItem);
      }
    } else if (page > 1) {
      pendingPageNavRef.current = {
        targetPage: page - 1,
        select: 'last',
        fromRowIds: new Set(rows.map((r) => getRowId(r))),
      };
      onPageChange(page - 1, pageSize);
    }
  }, [hasPrevious, currentIndex, flattenedRows, rows, page, pageSize, onPageChange, onNavigatePrevious, selectRow, effectiveOnSelect, beforeCloseRef, effectiveMode, panelOpen, manager, onSelect, getRowId]);

  const handleNavigateNext = useCallback(async () => {
    if (!hasNext) return;
    if (beforeCloseRef.current) {
      const canChange = await beforeCloseRef.current();
      if (!canChange) return;
    }

    if (currentIndex >= 0 && currentIndex < flattenedRows.length - 1) {
      const nextItem = flattenedRows[currentIndex + 1];
      if (nextItem) {
        if (onNavigateNext) {
          await onNavigateNext(nextItem);
        } else {
          selectRow(nextItem);
          const isDrawerOrModal = effectiveMode === 'drawer' || effectiveMode === 'modal';
          if (isDrawerOrModal && !panelOpen) {
            if (manager?.setSelectedItem) {
              manager.setSelectedItem(nextItem);
            }
            if (onSelect) {
              onSelect(nextItem);
            }
          } else {
            effectiveOnSelect(nextItem);
          }
        }
      }
    } else if (currentIndex === -1 && flattenedRows.length > 0) {
      const firstItem = flattenedRows[0];
      if (firstItem) {
        effectiveOnSelect(firstItem);
      }
    } else if (page < totalPages) {
      pendingPageNavRef.current = {
        targetPage: page + 1,
        select: 'first',
        fromRowIds: new Set(rows.map((r) => getRowId(r))),
      };
      onPageChange(page + 1, pageSize);
    }
  }, [hasNext, currentIndex, flattenedRows, rows, page, pageSize, totalPages, onPageChange, onNavigateNext, selectRow, effectiveOnSelect, beforeCloseRef, effectiveMode, panelOpen, manager, onSelect, getRowId]);

  // 3. Capa de Teclado
  const isKeyboardEnabled = useMemo(() => {
    if (!enableItemNavigation || isCreating || isExpanded) return false;
    const isModalOrDrawer = effectiveMode === 'modal' || effectiveMode === 'drawer';
    if (isModalOrDrawer && panelOpen) return false;
    return true;
  }, [enableItemNavigation, isCreating, isExpanded, effectiveMode, panelOpen]);

  useItemTreeKeyboardNavigation<T>({
    selection,
    enabled: isKeyboardEnabled,
    onAction: (item) => {
      if (effectiveMode === 'fullscreen') {
        setIsNavigatedView(true);
      } else if (isInlineSplit) {
        setIsNavigatedView(false);
      }
      setPanelOpen(true);
      if (manager) {
        void manager.openView(item);
      } else if (onSelect) {
        onSelect(item);
      }
    },
    onEdit: (item) => {
      if (effectiveMode === 'fullscreen') {
        setIsNavigatedView(true);
      } else if (isInlineSplit) {
        setIsNavigatedView(false);
      }
      setPanelOpen(true);
      if (manager?.openEdit) {
        void manager.openEdit(item);
      } else if (manager) {
        void manager.openView(item);
      } else if (onSelect) {
        onSelect(item);
      }
    },
    onNavigateNext: handleNavigateNext,
    onNavigatePrevious: handleNavigatePrevious,
  });

  return {
    expandedRows,
    setExpandedRows,
    flattenedRows,
    currentIndex,
    globalIndex,
    globalTotal,
    hasPrevious,
    hasNext,
    selectRow,
    handleNavigateNext,
    handleNavigatePrevious,
    collectAllUniqueKeys,
    findSelectedUniqueKey,
    isNavigatingCrossPage: Boolean(pendingPageNavRef.current),
    selectedBatchIds: selection.selectedBatchIds,
    selectedBatchSet: selection.selectedBatchSet,
    selectedBatchItems: selection.selectedBatchItems,
    selectedBatchCount: selection.selectedBatchCount,
    isBatchSelected: selection.isBatchSelected,
    toggleBatchSelect: selection.toggleBatchSelect,
    selectBatchAll: selection.selectBatchAll,
    clearBatchSelection: selection.clearBatchSelection,
    setSelectedBatchIds: selection.setSelectedBatchIds,
    isAllBatchSelected: selection.isAllBatchSelected,
    isSomeBatchSelected: selection.isSomeBatchSelected,
  };
}
