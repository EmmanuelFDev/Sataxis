import { cn } from '@/lib/utils';
import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { AnimatePresence, type Transition } from 'framer-motion';
import React, { useCallback } from 'react';
import { useTableSelectionSelector } from '../../TableSelection';
import { DEFAULT_ROW_HEIGHT } from '../DataTable.constants';
import type { DataTableColDef, DataTableRowHeight, VisibleDataRow } from '../DataTable.types';
import { DataTableCell } from './DataTableCell';

export interface DataTableRowProps<T extends GridValidRowModel = GridValidRowModel> {
  visibleRow: VisibleDataRow<T>;
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  gridTemplateColumns: string;
  treeColIndex: number;
  rowHeight: DataTableRowHeight;
  isSelected: boolean;
  customRowClass?: string;
  rowDividers?: boolean;
  onRowClick?: (item: T, e: React.MouseEvent) => void;
  onRowDoubleClick?: (item: T) => void;
  onToggleTree?: (hierarchicalKey: string, rowId: string | number) => void;
  style?: React.CSSProperties;
  'data-index'?: number;
  isFieldVisible?: (field: string) => boolean;
  animated?: boolean;
  columnTransition?: Transition;
}

function areRowPropsEqual<T extends GridValidRowModel>(
  prev: DataTableRowProps<T>,
  next: DataTableRowProps<T>
): boolean {
  if (prev.visibleRow.key !== next.visibleRow.key) return false;
  if (prev.visibleRow.rowId !== next.visibleRow.rowId) return false;
  if (prev.visibleRow.item !== next.visibleRow.item) return false;
  if (prev.visibleRow.depth !== next.visibleRow.depth) return false;
  if (prev.visibleRow.isExpanded !== next.visibleRow.isExpanded) return false;
  if (prev.visibleRow.hasChildren !== next.visibleRow.hasChildren) return false;
  if (prev.isSelected !== next.isSelected) return false;
  if (prev.gridTemplateColumns !== next.gridTemplateColumns) return false;
  if (prev.columns !== next.columns) return false;
  if (prev.rowHeight !== next.rowHeight) return false;
  if (prev.treeColIndex !== next.treeColIndex) return false;
  if (prev.rowDividers !== next.rowDividers) return false;
  if (prev.customRowClass !== next.customRowClass) return false;
  if (prev.onRowClick !== next.onRowClick) return false;
  if (prev.onRowDoubleClick !== next.onRowDoubleClick) return false;
  if (prev.onToggleTree !== next.onToggleTree) return false;
  if (prev.isFieldVisible !== next.isFieldVisible) return false;
  if (prev.animated !== next.animated) return false;
  if (prev.columnTransition !== next.columnTransition) return false;
  if (prev.style?.transform !== next.style?.transform) return false;
  if (prev.style?.height !== next.style?.height) return false;
  if (prev.style?.top !== next.style?.top) return false;

  return true;
}

export const DataTableRow = React.memo(function DataTableRow<T extends GridValidRowModel>({
  visibleRow,
  columns,
  gridTemplateColumns,
  treeColIndex,
  rowHeight,
  isSelected,
  customRowClass,
  rowDividers = false,
  onRowClick,
  onRowDoubleClick,
  onToggleTree,
  style,
  'data-index': dataIndex,
  isFieldVisible,
  animated = false,
  columnTransition,
}: DataTableRowProps<T>) {
  const { item, rowId, depth, hasChildren, isExpanded, key } = visibleRow;
  const isBatchSelected = useTableSelectionSelector<T, boolean>(
    useCallback(
      (selection) => selection.enabled && selection.selectedSet.has(rowId),
      [rowId],
    ),
  );
  const minimumRowHeight = rowHeight === 'auto' ? DEFAULT_ROW_HEIGHT : rowHeight;

  const rowClassName = cn(
    'MuiDataGrid-row group MuiDataGrid-row--firstVisible recursive-flex-table-row relative w-full border-none cursor-pointer transition-colors duration-150 select-none',
    isBatchSelected && 'splitLayout-row--batch-selected',
    !isBatchSelected && isSelected && 'splitLayout-row--selected',
    !isBatchSelected && !isSelected && 'hover:bg-gray-50/70 dark:hover:bg-zinc-800/50',
    customRowClass
  );

  const combinedStyle: React.CSSProperties = {
    ...style,
    display: 'grid',
    gridTemplateColumns,
    minHeight: `${minimumRowHeight}px`,
    height: rowHeight === 'auto' ? 'auto' : `${rowHeight}px`,
  };

  const dividerElement = rowDividers ? (
    <div
      aria-hidden="true"
      className="absolute bottom-0 inset-x-2.5 z-30 h-px pointer-events-none bg-gradient-to-r from-transparent via-border-soft to-transparent"
    />
  ) : null;

  const hasSelectionCol = columns[0]?.field === '__selection__';
  const cells = columns.map((col, colIdx) => (
    <DataTableCell<T>
      key={col.field}
      col={col}
      colIdx={colIdx}
      item={item}
      rowId={rowId}
      depth={depth}
      isTreeCol={treeColIndex >= 0 && colIdx === treeColIndex}
      isAfterSelection={hasSelectionCol && colIdx === 1}
      hasChildren={hasChildren}
      isExpanded={isExpanded}
      hierarchicalKey={key}
      onToggleTree={onToggleTree}
      isFieldVisible={isFieldVisible}
      animated={animated}
      columnTransition={columnTransition}
    />
  ));

  return (
    <div
      data-index={dataIndex}
      data-row-id={String(rowId)}
      className={rowClassName}
      style={combinedStyle}
      onMouseDown={(e) => {
        if (e.shiftKey) {
          e.preventDefault();
        }
      }}
      onClick={(e) => onRowClick?.(item, e)}
      onDoubleClick={() => onRowDoubleClick?.(item)}
    >
      {animated ? (
        <AnimatePresence initial={false} mode="popLayout">
          {cells}
        </AnimatePresence>
      ) : (
        cells
      )}
      {dividerElement}
    </div>
  );
}, areRowPropsEqual) as <T extends GridValidRowModel>(props: DataTableRowProps<T>) => React.ReactElement | null;
