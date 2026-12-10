import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { motion, type Transition } from 'framer-motion';
import React from 'react';
import { cn } from '@/lib/utils';
import { TREE_INDENT_PX } from '../DataTable.constants';
import type { DataTableColDef, DataTableRenderCellParams } from '../DataTable.types';
import { pinnedBoundaryClass, pinnedColumnStyle } from '../model/pinnedColumns';
import { DataTableTreeToggle } from './DataTableTreeToggle';

export interface DataTableCellProps<T extends GridValidRowModel = GridValidRowModel> {
  col: GridColDef<T> | DataTableColDef<T>;
  colIdx: number;
  item: T;
  rowId: string | number;
  depth: number;
  isTreeCol: boolean;
  hasChildren: boolean;
  isExpanded: boolean;
  hierarchicalKey: string;
  onToggleTree?: (hierarchicalKey: string, rowId: string | number) => void;
  isFieldVisible?: (field: string) => boolean;
  animated?: boolean;
  columnTransition?: Transition;
  isAfterSelection?: boolean;
}

function renderCellContent<T extends GridValidRowModel>(
  col: GridColDef<T> | DataTableColDef<T>,
  item: T,
  rowId: string | number,
  isFieldVisible?: (field: string) => boolean
): React.ReactNode {
  const value = (item as Record<string, unknown>)[col.field];

  if (col.renderCell) {
    const params = {
      row: item,
      value,
      field: col.field,
      id: rowId,
      rowNode: {},
      api: {},
      colDef: col,
      getValue: () => value,
      formattedValue: value,
      isEditable: false,
      hasFocus: false,
      cellMode: 'view',
      tabIndex: 0,
      isFieldVisible,
    } as unknown as DataTableRenderCellParams<T>;

    return col.renderCell(params);
  }

  const stringVal = value !== undefined && value !== null ? String(value) : '';
  return (
    <div className="truncate w-full text-sm font-normal text-primary-color" title={stringVal}>
      {stringVal}
    </div>
  );
}

export const DataTableCell = React.memo(
  React.forwardRef(function DataTableCell<T extends GridValidRowModel>(
    {
      col,
      item,
      rowId,
      depth,
      isTreeCol,
      hasChildren,
      isExpanded,
      hierarchicalKey,
      onToggleTree,
      isFieldVisible,
      animated = false,
      columnTransition,
      isAfterSelection = false,
    }: DataTableCellProps<T>,
    ref: React.ForwardedRef<HTMLDivElement>
  ) {
    const isSelection = col.field === '__selection__';
    const isActions = col.field === 'actions';
    const horizontalPaddingClass = isAfterSelection ? 'pl-2.5 pr-3' : 'px-3';
    const columnClassName = typeof col.cellClassName === 'string' ? col.cellClassName : undefined;
    const pinned = (col as DataTableColDef<T>).pinned;
    const pinnedStyle = pinnedColumnStyle(col);
    const pinnedBoundary = pinnedBoundaryClass(col);
    const contentAlignmentClass = col.align === 'center'
      ? 'justify-center'
      : col.align === 'right'
        ? 'justify-end'
        : 'justify-start';

    const handleClick = (e: React.MouseEvent) => {
      if (isActions || isSelection) {
        e.stopPropagation();
      }
    };

    const handleDoubleClick = (e: React.MouseEvent) => {
      if (isActions || isSelection) {
        e.stopPropagation();
      }
    };

    const cellContent = renderCellContent(col, item, rowId, isFieldVisible);

    if (isTreeCol) {
      const treeContent = (
        <div
          style={{
            paddingLeft: depth > 0 ? `${depth * TREE_INDENT_PX}px` : '0',
          }}
          className="flex items-center w-full h-full min-w-0 overflow-hidden"
        >
          <DataTableTreeToggle
            visible={hasChildren}
            isExpanded={isExpanded}
            title={isExpanded ? 'Colapsar sub-elementos' : 'Expandir sub-elementos'}
            onClick={(e) => {
              e.stopPropagation();
              onToggleTree?.(hierarchicalKey, rowId);
            }}
          />
          <div className="flex-1 min-w-0 h-full flex items-center overflow-hidden">
            {cellContent}
          </div>
        </div>
      );

      if (animated) {
        return (
          <motion.div
            ref={ref}
            data-field={col.field}
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{
              opacity: 0,
              pointerEvents: 'none',
              transition: { duration: 0.2, ease: 'easeOut' },
            }}
            transition={columnTransition}
            style={pinnedStyle}
            onClick={handleClick}
            onDoubleClick={handleDoubleClick}
            className={cn(
              'MuiDataGrid-cell h-full flex items-center min-w-0 box-border',
              horizontalPaddingClass,
              columnClassName,
              pinned && 'data-table-pinned-cell sticky z-20',
              pinnedBoundary,
              (isActions || isSelection) && 'justify-center'
            )}
          >
            {treeContent}
          </motion.div>
        );
      }

      return (
        <div
          ref={ref}
          data-field={col.field}
          style={pinnedStyle}
          onClick={handleClick}
          onDoubleClick={handleDoubleClick}
          className={cn(
            'MuiDataGrid-cell h-full flex items-center min-w-0 box-border',
            horizontalPaddingClass,
            columnClassName,
            pinned && 'data-table-pinned-cell sticky z-20',
            pinnedBoundary,
            (isActions || isSelection) && 'justify-center'
          )}
        >
          {treeContent}
        </div>
      );
    }

    if (animated) {
      return (
        <motion.div
          ref={ref}
          data-field={col.field}
          initial={{ opacity: 0 }}
          animate={{ opacity: 1 }}
          exit={{
            opacity: 0,
            pointerEvents: 'none',
            transition: { duration: 0.2, ease: 'easeOut' },
          }}
          transition={columnTransition}
          style={pinnedStyle}
          onClick={handleClick}
          onDoubleClick={handleDoubleClick}
          className={cn(
            'MuiDataGrid-cell h-full flex items-center min-w-0 box-border',
            columnClassName,
            pinned && 'data-table-pinned-cell sticky z-20',
            pinnedBoundary,
            !(isActions || isSelection) && horizontalPaddingClass,
            (isActions || isSelection) && 'justify-center'
          )}
        >
          <div
            className={cn(
              'w-full h-full flex items-center min-w-0',
              contentAlignmentClass,
              (isActions || isSelection) && 'justify-center'
            )}
          >
            {cellContent}
          </div>
        </motion.div>
      );
    }

    return (
      <div
        ref={ref}
        data-field={col.field}
        style={pinnedStyle}
        onClick={handleClick}
        onDoubleClick={handleDoubleClick}
        className={cn(
          'MuiDataGrid-cell h-full flex items-center min-w-0 box-border',
          columnClassName,
          pinned && 'data-table-pinned-cell sticky z-20',
          pinnedBoundary,
          !(isActions || isSelection) && horizontalPaddingClass,
          (isActions || isSelection) && 'justify-center'
        )}
      >
        <div
          className={cn(
            'w-full h-full flex items-center min-w-0',
            contentAlignmentClass,
            (isActions || isSelection) && 'justify-center'
          )}
        >
          {cellContent}
        </div>
      </div>
    );
  })
) as <T extends GridValidRowModel>(
  props: DataTableCellProps<T> & { ref?: React.Ref<HTMLDivElement> }
) => React.ReactElement | null;
