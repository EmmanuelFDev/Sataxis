import { useEffect, useMemo, useRef, useState } from 'react';
import {
  DataGrid as MuiDataGrid,
  type GridValidRowModel,
  type DataGridProps as MuiDataGridProps,
  type GridSortModel,
} from "@mui/x-data-grid";
import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';
import { cn } from '@/lib/utils';
import { esES } from "@mui/x-data-grid/locales";
import { CustomNoRowsOverlay } from "./components/CustomNoRowsOverlay";
import type { DataTableLoadingVariant } from '../DataTable';
import { hasWrappedTextColumns } from '../DataTable/wrapTextColumns';
import { DEFAULT_TABLE_LOADING_VARIANT } from '../tableLoading.config';

import { useTableSelection } from "../TableSelection";

export type DataGridSize = "sm" | "full";

export type DataGridProps<Row extends GridValidRowModel = GridValidRowModel> = MuiDataGridProps<Row> & {
  size?: DataGridSize;
  /** Resalta el contenedor de encabezados con el mismo fondo del separador de grupos. */
  emphasizedHeader?: boolean;
  /** Variante del indicador de carga inicial y de refresco. @default 'skeleton' */
  loadingVariant?: DataTableLoadingVariant;
  /** Aplica una máscara dinámica únicamente al viewport desplazable de filas. */
  scrollMask?: boolean;
};

const DEFAULT_PAGE_SIZE_OPTIONS = [10, 20, 50, 100];
const DEFAULT_COLUMN_VISIBILITY_MODEL = {};
const automaticRowHeight = () => 'auto' as const;

const FONT_FAMILY =
  '"Inter Variable", "Inter", "SF Pro Display", -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Oxygen, Ubuntu, Cantarell, "Open Sans", "Helvetica Neue", "Linear Thai", sans-serif';

function ColumnSortedAscendingIcon({ className, sortingOrder: _sortingOrder, ...props }: any) {
  return <ArrowUp {...props} className={cn("w-3.5 h-3.5 shrink-0 text-current", className)} aria-hidden="true" />;
}

function ColumnSortedDescendingIcon({ className, sortingOrder: _sortingOrder, ...props }: any) {
  return <ArrowDown {...props} className={cn("w-3.5 h-3.5 shrink-0 text-current", className)} aria-hidden="true" />;
}

function ColumnUnsortedIcon({ className, sortingOrder: _sortingOrder, ...props }: any) {
  return <ArrowUpDown {...props} className={cn("w-3.5 h-3.5 shrink-0 text-current", className)} aria-hidden="true" />;
}

export function DataGrid<Row extends GridValidRowModel = GridValidRowModel>({
  className = "",
  paginationMode: propPaginationMode,
  pageSizeOptions = DEFAULT_PAGE_SIZE_OPTIONS,
  columnVisibilityModel = DEFAULT_COLUMN_VISIBILITY_MODEL,
  checkboxSelection = false,
  columnHeaderHeight = 40,
  rowHeight = 50,
  rowSelection = false,
  hideFooter = true,
  disableColumnMenu = true,
  disableColumnResize = false,
  size = "sm",
  emphasizedHeader = false,
  loading = false,
  loadingVariant = DEFAULT_TABLE_LOADING_VARIANT,
  scrollMask = false,
  rows = [],
  slots,
  slotProps,
  localeText = esES.components.MuiDataGrid.defaultProps.localeText,
  sx,
  getRowClassName: propGetRowClassName,
  getRowHeight: propGetRowHeight,
  ...props
}: DataGridProps<Row>) {
  const rootRef = useRef<HTMLDivElement>(null);
  const [scrollEdges, setScrollEdges] = useState({ top: false, bottom: false });
  const selectionCtx = useTableSelection();
  const sizeClassName = size === "sm" ? "sharedDataGridSm" : "sharedDataGridFull";
  const paginationMode = propPaginationMode ?? (props.rowCount !== undefined ? "server" : "client");
  const loadingOverlayVariant = loadingVariant === 'spinner' ? 'circular-progress' : 'skeleton';
  const getRowHeight = propGetRowHeight ?? (hasWrappedTextColumns(props.columns) ? automaticRowHeight : undefined);
  // MUI interpreta una referencia nueva como cambio de orden y vuelve a la primera página.
  const sortModelKey = JSON.stringify(props.sortModel);
  const sortModel = useMemo<GridSortModel | undefined>(
    () => sortModelKey === undefined ? undefined : JSON.parse(sortModelKey),
    [sortModelKey],
  );

  useEffect(() => {
    if (!scrollMask) {
      setScrollEdges({ top: false, bottom: false });
      return;
    }
    const scroller = rootRef.current?.querySelector<HTMLElement>('.MuiDataGrid-virtualScroller');
    if (!scroller) return;
    const update = () => {
      const threshold = 4;
      const top = scroller.scrollTop > threshold;
      const bottom = scroller.scrollHeight > scroller.clientHeight
        && scroller.scrollTop + scroller.clientHeight < scroller.scrollHeight - threshold;
      setScrollEdges(current => current.top === top && current.bottom === bottom ? current : { top, bottom });
    };
    update();
    scroller.addEventListener('scroll', update, { passive: true });
    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(update);
    observer?.observe(scroller);
    if (scroller.firstElementChild) observer?.observe(scroller.firstElementChild);
    return () => {
      scroller.removeEventListener('scroll', update);
      observer?.disconnect();
    };
  }, [loading, rows.length, scrollMask]);

  const scrollMaskImage = !scrollMask || !scrollEdges.top && !scrollEdges.bottom
    ? undefined
    : scrollEdges.top && scrollEdges.bottom
      ? 'linear-gradient(to bottom, transparent 0, #000 2.5rem, #000 calc(100% - 2.5rem), transparent 100%)'
      : scrollEdges.top
        ? 'linear-gradient(to bottom, transparent 0, #000 2.5rem, #000 100%)'
        : 'linear-gradient(to bottom, #000 0, #000 calc(100% - 2.5rem), transparent 100%)';

  const getRowClassName = (params: any) => {
    const customClass = propGetRowClassName ? propGetRowClassName(params) : "";
    const isBatchSelected = selectionCtx.enabled && selectionCtx.isSelected(params.id);
    return `${customClass} ${isBatchSelected ? "splitLayout-row--batch-selected" : ""}`.trim();
  };

  return (
    <MuiDataGrid<Row>
      ref={rootRef}
      rows={rows}
      loading={loading}
      aria-busy={loading}
      paginationMode={paginationMode}
      pageSizeOptions={pageSizeOptions}
      columnVisibilityModel={columnVisibilityModel}
      checkboxSelection={checkboxSelection}
      columnHeaderHeight={columnHeaderHeight}
      rowHeight={rowHeight}
      getRowHeight={getRowHeight}
      rowSelection={rowSelection}
      hideFooter={hideFooter}
      disableColumnMenu={disableColumnMenu}
      localeText={localeText}
      slots={{
        noRowsOverlay: CustomNoRowsOverlay,
        columnSortedAscendingIcon: ColumnSortedAscendingIcon,
        columnSortedDescendingIcon: ColumnSortedDescendingIcon,
        columnUnsortedIcon: ColumnUnsortedIcon,
        ...slots,
      }}
      slotProps={{
        ...slotProps,
        loadingOverlay: {
          variant: loadingOverlayVariant,
          noRowsVariant: loadingOverlayVariant,
          ...slotProps?.loadingOverlay,
        },
      }}
      disableColumnResize={disableColumnResize}
      getRowClassName={getRowClassName}
      sx={{
        fontFamily: FONT_FAMILY,
        "& .MuiDataGrid-cell, & .MuiDataGrid-columnHeaderTitle, & .MuiDataGrid-columnHeader": {
          fontFamily: FONT_FAMILY,
        },
        "& .MuiDataGrid-overlayWrapper": {
          minHeight: 220,
        },
        "& .MuiDataGrid-overlay": {
          minHeight: 220,
        },
        ...(scrollMask ? {
          '& .MuiDataGrid-virtualScroller': {
            WebkitMaskImage: scrollMaskImage,
            maskImage: scrollMaskImage,
          },
        } : {}),
        ...sx,
      }}
      {...props}
      sortModel={sortModel}
      className={cn('sharedDataGrid', sizeClassName, emphasizedHeader && 'sharedDataGridHeaderEmphasized', className)}
    />
  );
}
