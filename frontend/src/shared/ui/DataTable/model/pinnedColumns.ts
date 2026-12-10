import type { CSSProperties } from 'react';
import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import type { DataTableColDef, DataTablePinnedSide } from '../DataTable.types';

function configuredWidth<T extends GridValidRowModel>(column: GridColDef<T> | DataTableColDef<T>) {
  if (typeof column.width === 'number') return column.width;
  return column.minWidth ?? 140;
}

function pinnedSide<T extends GridValidRowModel>(column: GridColDef<T> | DataTableColDef<T>) {
  return (column as DataTableColDef<T>).pinned;
}

export function applyPinnedColumnLayout<T extends GridValidRowModel>(
  columns: readonly (GridColDef<T> | DataTableColDef<T>)[],
): (GridColDef<T> | DataTableColDef<T>)[] {
  const orderedColumns = [
    ...columns.filter(column => pinnedSide(column) === 'left'),
    ...columns.filter(column => !pinnedSide(column)),
    ...columns.filter(column => pinnedSide(column) === 'right'),
  ];
  const leftIndexes = orderedColumns.map((column, index) => pinnedSide(column) === 'left' ? index : -1).filter(index => index >= 0);
  const rightIndexes = orderedColumns.map((column, index) => pinnedSide(column) === 'right' ? index : -1).filter(index => index >= 0);
  const lastLeft = leftIndexes.at(-1);
  const firstRight = rightIndexes[0];
  let leftOffset = 0;
  const leftOffsets = new Map<number, number>();
  leftIndexes.forEach(index => {
    leftOffsets.set(index, leftOffset);
    leftOffset += configuredWidth(orderedColumns[index]);
  });
  let rightOffset = 0;
  const rightOffsets = new Map<number, number>();
  [...rightIndexes].reverse().forEach(index => {
    rightOffsets.set(index, rightOffset);
    rightOffset += configuredWidth(orderedColumns[index]);
  });

  return orderedColumns.map((column, index) => {
    const side = pinnedSide(column);
    if (!side) return column;
    const width = configuredWidth(column);
    return {
      ...column,
      width,
      minWidth: width,
      flex: 0,
      resizable: false,
      pinnedOffset: side === 'left' ? leftOffsets.get(index) : rightOffsets.get(index),
      pinnedBoundary: side === 'left' ? index === lastLeft : index === firstRight,
    } satisfies DataTableColDef<T>;
  });
}

export function pinnedColumnStyle<T extends GridValidRowModel>(
  column: GridColDef<T> | DataTableColDef<T>,
): CSSProperties | undefined {
  const configured = column as DataTableColDef<T>;
  if (!configured.pinned) return undefined;
  return configured.pinned === 'left'
    ? { position: 'sticky', left: configured.pinnedOffset ?? 0 }
    : { position: 'sticky', right: configured.pinnedOffset ?? 0 };
}

export function pinnedBoundaryClass<T extends GridValidRowModel>(
  column: GridColDef<T> | DataTableColDef<T>,
) {
  const configured = column as DataTableColDef<T>;
  if (!configured.pinnedBoundary) return undefined;
  return configured.pinned === 'left'
    ? 'data-table-pinned-boundary-left'
    : 'data-table-pinned-boundary-right';
}

export function pinnedColumnsWidth<T extends GridValidRowModel>(
  columns: readonly (GridColDef<T> | DataTableColDef<T>)[],
  side: DataTablePinnedSide,
) {
  return columns
    .filter(column => pinnedSide(column) === side)
    .reduce((total, column) => total + configuredWidth(column), 0);
}
