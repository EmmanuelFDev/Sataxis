import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';

export const WRAP_TEXT_COLUMN = {
  headerClassName: 'tableColumnWrapText',
  cellClassName: 'tableColumnWrapText',
  minWidth: 120,
} as const;

export function hasWrappedTextColumns<Row extends GridValidRowModel>(columns: readonly GridColDef<Row>[]): boolean {
  return columns.some(column => column.cellClassName === WRAP_TEXT_COLUMN.cellClassName);
}
