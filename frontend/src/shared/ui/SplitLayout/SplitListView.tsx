import { cn } from '@/lib/utils';
import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import React from 'react';
import type { ReactNode } from 'react';
import { DataTable, type DataTableLoadingVariant, type DataTableRowGrouping, type DataTableRowHeight } from '../DataTable';
import { ExpandableSearchInput } from '../Inputs/ExpandableSearchInput';
import { Pagination } from '../Pagination/Pagination';
import { useTableSelection } from '../TableSelection';
import { TableWrap } from '../TableWrap/TableWrap';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { DEFAULT_TABLE_LOADING_VARIANT } from '../tableLoading.config';

import { HiddenByFiltersNotice } from './HiddenByFiltersNotice';
import type { SplitLayoutMode } from './SplitLayoutContext';

export type SplitListWidth = '1/2' | '1/3';

export const LIST_WIDTH_CLASSES: Record<SplitListWidth, string> = {
  '1/2': 'w-1/2',
  '1/3': 'w-1/3',
};

export interface SplitListViewProps<T extends GridValidRowModel> {
  rows: T[];
  columns: GridColDef<T>[];
  getRowId: (row: T) => string | number;
  total: number;
  hiddenCount?: number;
  onClearFilters?: () => void;
  entitySingular?: string;
  entityPlural?: string;
  page: number;
  pageSize: number;
  pageSizeOptions?: readonly number[];
  onPageChange: (page: number, pageSize: number) => void;
  selected: T | null;
  onSelect: (item: T | null) => void;
  onRowClick?: (item: T) => boolean | void;
  showDetail: boolean;
  isInlineSplit: boolean;
  listWidth: SplitListWidth;
  showListHeader: boolean;
  headerLabel?: ReactNode;
  search?: string;
  onSearchChange?: (search: string) => void;
  searchPlaceholder?: string;
  refreshSlot?: ReactNode;
  listHeaderActions?: ReactNode;
  rowSpacing?: number;
  rowDividers?: boolean;
  rowHeight?: DataTableRowHeight;
  showColumnHeaders?: boolean;
  loading?: boolean;
  loadingVariant?: DataTableLoadingVariant;
  /** Habilita ScrollMask en el viewport de la tabla cuando se muestra como panel. */
  scrollMask?: boolean;
  layoutMode?: SplitLayoutMode;
  paginationMode?: 'normal' | 'minimal';
  setIsNavigatedView: (isNavigatedView: boolean) => void;
  setIsMaximized: (isMaximized: boolean) => void;
  getChildren?: (row: T) => readonly T[] | undefined;
  rowGrouping?: DataTableRowGrouping<T>;
  showPagination?: boolean;
  defaultExpanded?: boolean;
  expandedRows?: Record<string, boolean>;
  onExpandedRowsChange?: (expanded: Record<string, boolean> | ((prev: Record<string, boolean>) => Record<string, boolean>)) => void;
  expandedRowIds?: ReadonlySet<string | number>;
  onExpandedRowIdsChange?: (ids: ReadonlySet<string | number>) => void;
  /**
   * Si hay filtros reales activos más allá del filtro de estado por defecto.
   * El aviso de ítems ocultos solo se muestra cuando esta prop es `true`.
   */
  hasActiveFilters?: boolean;
  animated?: boolean;
  disableHorizontalScroll?: boolean;
  getRowClassName?: (params: { row: T; id: string | number }) => string;
}

export function SplitPanelHeader({ children, className = '' }: { children?: ReactNode; className?: string }) {
  return (
    <div className={cn('flex items-center justify-between px-3 min-h-10 border-b border-soft shrink-0 gap-2 ', className)}>
      {children}
    </div>
  );
}

export const SplitListView = React.memo(function SplitListView<T extends GridValidRowModel>({
  rows,
  columns,
  getRowId,
  total,
  hiddenCount = 0,
  onClearFilters,
  entitySingular,
  entityPlural,
  page,
  pageSize,
  pageSizeOptions,
  onPageChange,
  selected,
  onSelect,
  onRowClick,
  showDetail,
  isInlineSplit,
  listWidth,
  showListHeader,
  headerLabel,
  search,
  onSearchChange,
  searchPlaceholder,
  refreshSlot,
  listHeaderActions,
  rowHeight,
  rowDividers,
  showColumnHeaders,
  loading = false,
  loadingVariant = DEFAULT_TABLE_LOADING_VARIANT,
  scrollMask = false,
  layoutMode = 'split',
  paginationMode = 'normal',
  setIsNavigatedView,
  setIsMaximized,
  getChildren,
  rowGrouping,
  showPagination = true,
  defaultExpanded,
  expandedRows,
  onExpandedRowsChange,
  expandedRowIds,
  onExpandedRowIdsChange,
  hasActiveFilters = false,
  animated,
  disableHorizontalScroll = false,
  getRowClassName,
}: SplitListViewProps<T>) {
  const tableSelection = useTableSelection<T>();
  const selectedCount = tableSelection?.enabled && tableSelection.selectedCount > 0 ? tableSelection.selectedCount : undefined;
  const totalPages = Math.max(1, Math.ceil(total / pageSize));

  const handleRowClick = (item: T) => {
    if (onRowClick && onRowClick(item) === false) {
      return;
    }
    (onSelect as any)(item, { source: 'click', forceOpen: true });
    // Los breakpoints compactos se resuelven de forma central en
    // `useSplitLayoutCore`; este caso pertenece al modo fullscreen explícito.
    if (layoutMode === 'fullscreen') {
      setIsNavigatedView(true);
    } else if (isInlineSplit) {
      setIsNavigatedView(false);
    }
  };

  const handleRowDoubleClick = (item: T) => {
    if (onRowClick && onRowClick(item) === false) {
      return;
    }
    (onSelect as any)(item, { source: 'click', forceOpen: true });
    if (layoutMode === 'fullscreen' || layoutMode === 'panel') {
      setIsNavigatedView(true);
    } else if (layoutMode === 'split') {
      setIsMaximized(true);
    }
  };

  const effectiveHiddenCount = hiddenCount;

  return (
    <div
      className={cn(
        'flex flex-col flex-1 h-full min-h-0',
        isInlineSplit ? LIST_WIDTH_CLASSES[listWidth] : 'w-full',
        isInlineSplit && showDetail && 'border-r border-soft',
        !isInlineSplit && 'border-none'
      )}
    >
      {showListHeader && (
        <SplitPanelHeader>
          <div className="flex items-center gap-2 flex-1 min-w-0">
            {headerLabel && (
              <span className="text-xs font-semibold text-subtitle-color truncate">
                {headerLabel}
              </span>
            )}
            {search !== undefined && onSearchChange && (
              <ExpandableSearchInput
                value={search}
                onSearchChange={onSearchChange}
                placeholder={searchPlaceholder ?? 'Buscar...'}
                expandTrigger="click"
                searchMode="debounce"
              />
            )}
          </div>
          <div className="flex items-center gap-1.5 shrink-0">
            {listHeaderActions}
            {refreshSlot}
          </div>
        </SplitPanelHeader>
      )}

      {/* Contenedor de la Grilla */}
      {/*
       * En modo panel: el contenedor es flex-col con overflow-y-auto.
       * La tabla ocupa solo el espacio de sus filas (shrink-0), evitando
       * espacio en blanco cuando hay pocos resultados.
       * El HiddenByFiltersNotice va inmediatamente debajo de la tabla.
       * En otros modos: la tabla ocupa todo el espacio disponible (flex-1).
       */}
      {layoutMode === 'panel' ? (
        <div className="flex-1 min-h-0 flex flex-col overflow-y-auto">
          {/*
           * La tabla usa flex-1 por defecto para que el overlay de estado vacío
           * quede centrado verticalmente. Solo cuando hay filtros reales activos con
           * ítems ocultos cambia a shrink-0 para evitar el espacio en blanco entre
           * la última fila y el HiddenByFiltersNotice (en ese caso siempre hay filas
           * visibles, así que el overlay no aplica).
           */}
          <div className={cn(
            hasActiveFilters && effectiveHiddenCount > 0 && onClearFilters
              ? 'shrink-0'
              : 'flex-1 min-h-0',
            'flex flex-col overflow-hidden'
          )}>
            <TableWrap className="py-0">
              <DataTable<T>
                rows={rows}
                columns={columns}
                getChildren={getChildren}
                rowGrouping={rowGrouping}
                getRowId={getRowId}
                selected={selected}
                onRowClick={handleRowClick}
                onRowDoubleClick={handleRowDoubleClick}
                defaultExpanded={defaultExpanded}
                expandedRows={expandedRows}
                onExpandedRowsChange={onExpandedRowsChange}
                expandedRowIds={expandedRowIds}
                onExpandedRowIdsChange={onExpandedRowIdsChange}
                showColumnHeaders={showColumnHeaders}
                loading={loading}
                loadingVariant={loadingVariant}
                scrollMask={scrollMask}
                search={search}
                rowHeight={rowHeight}
                rowDividers={rowDividers}
                animated={animated}
                disableHorizontalScroll={disableHorizontalScroll}
                getRowClassName={getRowClassName}
              />
            </TableWrap>
          </div>
          {/* Aviso de elementos ocultos: solo en panel pequeño con filtros reales activos y filas en pantalla */}
          {hasActiveFilters && rows.length > 0 && effectiveHiddenCount > 0 && onClearFilters && (
            <HiddenByFiltersNotice
              hiddenCount={effectiveHiddenCount}
              onClearFilters={onClearFilters}
              entitySingular={entitySingular}
              entityPlural={entityPlural}
            />
          )}
        </div>
      ) : (
        <div className="flex-1 min-h-0 flex flex-col overflow-hidden">
          <TableWrap className="py-0">
            <DataTable<T>
              rows={rows}
              columns={columns}
              getChildren={getChildren}
              rowGrouping={rowGrouping}
              getRowId={getRowId}
              selected={selected}
              onRowClick={handleRowClick}
              onRowDoubleClick={handleRowDoubleClick}
              defaultExpanded={defaultExpanded}
              expandedRows={expandedRows}
              onExpandedRowsChange={onExpandedRowsChange}
              expandedRowIds={expandedRowIds}
              onExpandedRowIdsChange={onExpandedRowIdsChange}
              showColumnHeaders={showColumnHeaders}
              loading={loading}
              loadingVariant={loadingVariant}
              search={search}
              rowHeight={rowHeight}
              rowDividers={rowDividers}
              animated={animated}
              disableHorizontalScroll={disableHorizontalScroll}
              getRowClassName={getRowClassName}
            />
          </TableWrap>
        </div>
      )}

      {/* Paginación */}
      {showPagination !== false && total > 0 && (
        <div className={cn(
          "shrink-0 flex gap-2 justify-between items-center px-2",
          paginationMode === 'minimal' ? '' : 'border-none'
        )}>
          <Pagination
            minimal={paginationMode === 'minimal'}
            page={page}
            pageSize={pageSize}
            pageSizeOptions={pageSizeOptions}
            total={total}
            loading={loading}
            onPageChange={onPageChange}
            selectedCount={selectedCount}
          />
          {paginationMode === 'minimal' && (
            <div className="w-fit shrink-0 px-4 justify-center items-center">
              <UiTooltip text={`${total} registros en total (${pageSize} por página)`}>
                <span className="text-xs text-placeholder-color ml-auto select-none cursor-default">
                  Página {page} / {totalPages}
                </span>
              </UiTooltip>
            </div>
          )}
        </div>
      )}
    </div>
  );
}) as <T extends GridValidRowModel>(props: SplitListViewProps<T>) => React.ReactElement;
