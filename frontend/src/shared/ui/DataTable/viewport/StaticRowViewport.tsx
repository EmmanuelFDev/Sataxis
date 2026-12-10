import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import React from 'react';
import type {
  DataTableColDef,
  DataTableRowHeight,
  VisibleRow,
} from '../DataTable.types';
import { DataTableRow } from '../components/DataTableRow';
import { DataTableGroupRow } from '../components/DataTableGroupRow';

import type { Transition } from 'framer-motion';

export interface StaticRowViewportProps<T extends GridValidRowModel = GridValidRowModel> {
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
  isFieldVisible?: (field: string) => boolean;
  animated?: boolean;
  columnTransition?: Transition;
}

export const StaticRowViewport = React.memo(function StaticRowViewport<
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
  isFieldVisible,
  animated = false,
  columnTransition,
}: StaticRowViewportProps<T>) {
  return (
    <div className="w-full flex flex-col flex-1" data-testid="data-table-static-viewport">
      {visibleRows.map((row) => {
        if (row.kind === 'group') {
          return (
            <DataTableGroupRow<T>
              key={row.key}
              groupRow={row}
              columns={columns}
              gridTemplateColumns={gridTemplateColumns}
              withTableHeaders={withTableHeaders}
              firstContentColIndex={firstContentColIndex}
              onToggleGroup={onToggleGroup}
              sticky={stickyGroupHeaders}
              stickyTop={stickyGroupTop}
            />
          );
        }

        const customRowClass = getRowClassName
          ? getRowClassName({ row: row.item, id: row.rowId })
          : undefined;

        return (
          <DataTableRow<T>
            key={row.key}
            visibleRow={row}
            columns={columns}
            gridTemplateColumns={gridTemplateColumns}
            treeColIndex={treeColIndex}
            rowHeight={rowHeight}
            isSelected={isSelected(row.rowId)}
            customRowClass={customRowClass}
            rowDividers={rowDividers}
            onRowClick={onRowClick}
            onRowDoubleClick={onRowDoubleClick}
            onToggleTree={onToggleTree}
            isFieldVisible={isFieldVisible}
            animated={animated}
            columnTransition={columnTransition}
          />
        );
      })}
    </div>
  );
}) as <T extends GridValidRowModel>(props: StaticRowViewportProps<T>) => React.ReactElement | null;
