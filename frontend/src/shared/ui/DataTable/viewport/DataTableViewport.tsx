import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import React from 'react';
import { VIRTUALIZATION_THRESHOLD } from '../DataTable.constants';
import type {
  DataTableColDef,
  DataTableRowHeight,
  DataTableVirtualizationMode,
  VisibleRow,
} from '../DataTable.types';
import { StaticRowViewport } from './StaticRowViewport';
import { VirtualRowViewport } from './VirtualRowViewport';

import type { Transition } from 'framer-motion';

export interface DataTableViewportProps<T extends GridValidRowModel = GridValidRowModel> {
  visibleRows: readonly VisibleRow<T>[];
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  gridTemplateColumns: string;
  treeColIndex: number;
  firstContentColIndex: number;
  rowHeight: DataTableRowHeight;
  isSelected: (rowId: string | number) => boolean;
  getRowClassName?: (params: { row: T; id: string | number }) => string;
  rowDividers?: boolean;
  onRowClick?: (item: T, e: React.MouseEvent) => void;
  onRowDoubleClick?: (item: T) => void;
  onToggleTree?: (hierarchicalKey: string, rowId: string | number) => void;
  onToggleGroup?: (groupType: string) => void;
  withTableHeaders?: boolean;
  stickyGroupTop?: number;
  stickyGroupHeaders?: boolean;
  virtualization?: DataTableVirtualizationMode;
  scrollElementRef: React.RefObject<HTMLDivElement | null>;
  isFieldVisible?: (field: string) => boolean;
  animated?: boolean;
  columnTransition?: Transition;
}

export const DataTableViewport = React.memo(function DataTableViewport<
  T extends GridValidRowModel = GridValidRowModel,
>({
  visibleRows,
  columns,
  gridTemplateColumns,
  treeColIndex,
  firstContentColIndex,
  rowHeight,
  isSelected,
  getRowClassName,
  rowDividers,
  onRowClick,
  onRowDoubleClick,
  onToggleTree,
  onToggleGroup,
  withTableHeaders = false,
  stickyGroupTop = 0,
  stickyGroupHeaders = true,
  virtualization = 'auto',
  scrollElementRef,
  isFieldVisible,
  animated = false,
  columnTransition,
}: DataTableViewportProps<T>) {
  const shouldVirtualize =
    virtualization === 'on' ||
    (virtualization !== 'off' && visibleRows.length >= VIRTUALIZATION_THRESHOLD);

  if (shouldVirtualize) {
    return (
      <VirtualRowViewport<T>
        visibleRows={visibleRows}
        columns={columns}
        gridTemplateColumns={gridTemplateColumns}
        treeColIndex={treeColIndex}
        firstContentColIndex={firstContentColIndex}
        rowHeight={rowHeight}
        isSelected={isSelected}
        getRowClassName={getRowClassName}
        rowDividers={rowDividers}
        onRowClick={onRowClick}
        onRowDoubleClick={onRowDoubleClick}
        onToggleTree={onToggleTree}
        onToggleGroup={onToggleGroup}
        withTableHeaders={withTableHeaders}
        stickyGroupTop={stickyGroupTop}
        stickyGroupHeaders={stickyGroupHeaders}
        scrollElementRef={scrollElementRef}
        isFieldVisible={isFieldVisible}
        animated={animated}
        columnTransition={columnTransition}
      />
    );
  }

  return (
    <StaticRowViewport<T>
      visibleRows={visibleRows}
      columns={columns}
      gridTemplateColumns={gridTemplateColumns}
      treeColIndex={treeColIndex}
      firstContentColIndex={firstContentColIndex}
      rowHeight={rowHeight}
      isSelected={isSelected}
      getRowClassName={getRowClassName}
      rowDividers={rowDividers}
      onRowClick={onRowClick}
      onRowDoubleClick={onRowDoubleClick}
      onToggleTree={onToggleTree}
      onToggleGroup={onToggleGroup}
      withTableHeaders={withTableHeaders}
      stickyGroupTop={stickyGroupTop}
      stickyGroupHeaders={stickyGroupHeaders}
      isFieldVisible={isFieldVisible}
      animated={animated}
      columnTransition={columnTransition}
    />
  );
}) as <T extends GridValidRowModel>(props: DataTableViewportProps<T>) => React.ReactElement | null;
