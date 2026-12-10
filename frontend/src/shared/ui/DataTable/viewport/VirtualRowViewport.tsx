import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { defaultRangeExtractor, type Range, useVirtualizer } from '@tanstack/react-virtual';
import React, { useCallback, useRef } from 'react';
import {
  DEFAULT_AUTO_ROW_HEIGHT_ESTIMATE,
  DEFAULT_GROUP_HEADER_HEIGHT,
  DEFAULT_ROW_HEIGHT,
  VIRTUALIZATION_OVERSCAN,
} from '../DataTable.constants';
import type {
  DataTableColDef,
  DataTableRowHeight,
  VisibleRow,
} from '../DataTable.types';
import { DataTableRow } from '../components/DataTableRow';
import { DataTableGroupRow } from '../components/DataTableGroupRow';

import type { Transition } from 'framer-motion';

export interface VirtualRowViewportProps<T extends GridValidRowModel = GridValidRowModel> {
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
  scrollElementRef: React.RefObject<HTMLDivElement | null>;
  isFieldVisible?: (field: string) => boolean;
  animated?: boolean;
  columnTransition?: Transition;
}

export const VirtualRowViewport = React.memo(function VirtualRowViewport<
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
  scrollElementRef,
  isFieldVisible,
  animated = false,
  columnTransition,
}: VirtualRowViewportProps<T>) {
  const activeStickyGroupIndexRef = useRef<number | null>(null);

  const estimateSize = useCallback(
    (index: number) => {
      const row = visibleRows[index];
      if (!row) return DEFAULT_ROW_HEIGHT;
      if (row.kind === 'group') {
        return withTableHeaders ? DEFAULT_GROUP_HEADER_HEIGHT : 36;
      }
      return rowHeight === 'auto' ? DEFAULT_AUTO_ROW_HEIGHT_ESTIMATE : rowHeight;
    },
    [visibleRows, withTableHeaders, rowHeight]
  );

  const getItemKey = useCallback(
    (index: number) => {
      return visibleRows[index]?.key ?? String(index);
    },
    [visibleRows]
  );

  const rangeExtractor = useCallback(
    (range: Range) => {
      if (!stickyGroupHeaders) {
        activeStickyGroupIndexRef.current = null;
        return defaultRangeExtractor(range);
      }

      activeStickyGroupIndexRef.current = findActiveStickyGroupIndex(
        visibleRows,
        range.startIndex,
      );

      const indexes = defaultRangeExtractor(range);
      const activeStickyGroupIndex = activeStickyGroupIndexRef.current;
      if (activeStickyGroupIndex === null || indexes.includes(activeStickyGroupIndex)) {
        return indexes;
      }

      return [...indexes, activeStickyGroupIndex].sort((left, right) => left - right);
    },
    [stickyGroupHeaders, visibleRows],
  );

  const virtualizer = useVirtualizer({
    count: visibleRows.length,
    getScrollElement: () => scrollElementRef.current,
    estimateSize,
    getItemKey,
    overscan: VIRTUALIZATION_OVERSCAN,
    rangeExtractor,
  });

  const virtualItems = virtualizer.getVirtualItems();

  return (
    <div
      data-testid="data-table-virtual-viewport"
      className="w-full relative"
      style={{
        height: `${virtualizer.getTotalSize()}px`,
      }}
    >
      {virtualItems.map((virtualItem) => {
        const row = visibleRows[virtualItem.index];
        if (!row) return null;

        const isActiveStickyGroup =
          stickyGroupHeaders
          && row.kind === 'group'
          && activeStickyGroupIndexRef.current === virtualItem.index;
        const itemStyle: React.CSSProperties = isActiveStickyGroup
          ? {
              position: 'sticky',
              top: stickyGroupTop,
              left: 0,
              width: '100%',
              zIndex: 55,
            }
          : {
              position: 'absolute',
              top: 0,
              left: 0,
              width: '100%',
              transform: `translateY(${virtualItem.start}px)`,
            };

        if (row.kind === 'group') {
          return (
            <DataTableGroupRow<T>
              key={row.key}
              data-index={virtualItem.index}
              groupRow={row}
              columns={columns}
              gridTemplateColumns={gridTemplateColumns}
              withTableHeaders={withTableHeaders}
              firstContentColIndex={firstContentColIndex}
              onToggleGroup={onToggleGroup}
              sticky={isActiveStickyGroup}
              stickyTop={stickyGroupTop}
              style={itemStyle}
            />
          );
        }

        const customRowClass = getRowClassName
          ? getRowClassName({ row: row.item, id: row.rowId })
          : undefined;

        return (
          <div
            key={row.key}
            data-index={virtualItem.index}
            ref={rowHeight === 'auto' ? virtualizer.measureElement : undefined}
            style={itemStyle}
          >
            <DataTableRow<T>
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
          </div>
        );
      })}
    </div>
  );
}) as <T extends GridValidRowModel>(props: VirtualRowViewportProps<T>) => React.ReactElement | null;

export function findActiveStickyGroupIndex<T extends GridValidRowModel>(
  visibleRows: readonly VisibleRow<T>[],
  startIndex: number,
): number | null {
  for (let index = Math.min(startIndex, visibleRows.length - 1); index >= 0; index -= 1) {
    const row = visibleRows[index];
    if (row?.kind !== 'group') continue;
    return row.collapsed ? null : index;
  }

  return null;
}
