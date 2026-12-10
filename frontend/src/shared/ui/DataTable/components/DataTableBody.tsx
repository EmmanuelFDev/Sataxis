import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { Loader2 } from 'lucide-react';
import React from 'react';
import { CustomNoRowsOverlay } from '../../DataGrid/components/CustomNoRowsOverlay';
import { DEFAULT_TABLE_LOADING_VARIANT } from '../../tableLoading.config';
import { DEFAULT_ROW_HEIGHT } from '../DataTable.constants';
import type {
  DataTableColDef,
  DataTableLoadingVariant,
  DataTableRowHeight,
  DataTableSlots,
} from '../DataTable.types';
import { DataTableSkeleton } from '../DataTableSkeleton';

export interface DataTableBodyProps<T extends GridValidRowModel = GridValidRowModel> {
  loading?: boolean;
  loadingVariant?: DataTableLoadingVariant;
  rowsCount: number;
  search?: string;
  slots?: DataTableSlots;
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  gridTemplateColumns: string;
  rowHeight: DataTableRowHeight;
  rowDividers?: boolean;
  /** El contenedor de DataTable posiciona el vacío contra el viewport visible. */
  suppressNoRowsOverlay?: boolean;
  children: React.ReactNode;
}

export const DataTableBody = React.memo(function DataTableBody<
  T extends GridValidRowModel = GridValidRowModel,
>({
  loading = false,
  loadingVariant = DEFAULT_TABLE_LOADING_VARIANT,
  rowsCount,
  search,
  slots,
  columns,
  gridTemplateColumns,
  rowHeight,
  rowDividers = false,
  suppressNoRowsOverlay = false,
  children,
}: DataTableBodyProps<T>) {
  const NoRowsComponent = slots?.noRowsOverlay ?? CustomNoRowsOverlay;
  const LoadingComponent = slots?.loadingOverlay;

  const loadingContent = (() => {
    if (LoadingComponent) {
      return <LoadingComponent />;
    }

    if (loadingVariant === 'spinner') {
      return (
        <div
          role="status"
          aria-label="Cargando datos"
          className="flex flex-1 items-center justify-center py-12"
          data-testid="data-table-spinner"
        >
          <Loader2 className="size-5 animate-spin text-secondary-color" />
          <span className="sr-only">Cargando datos...</span>
        </div>
      );
    }

    return (
      <DataTableSkeleton<T>
        columns={columns as GridColDef<T>[]}
        gridTemplateColumns={gridTemplateColumns}
        rowHeight={rowHeight === 'auto' ? DEFAULT_ROW_HEIGHT : rowHeight}
        rowDividers={rowDividers}
      />
    );
  })();

  if (loading) {
    if (rowsCount === 0) return loadingContent;

    return (
      <>
        {children}
        <div className="absolute inset-0 z-[70] overflow-hidden bg-[var(--background-color)]">
          {loadingContent}
        </div>
      </>
    );
  }

  if (rowsCount === 0) {
    if (suppressNoRowsOverlay) return <>{children}</>;
    return <NoRowsComponent search={search} />;
  }

  return <>{children}</>;
}) as <T extends GridValidRowModel>(props: DataTableBodyProps<T>) => React.ReactElement | null;
