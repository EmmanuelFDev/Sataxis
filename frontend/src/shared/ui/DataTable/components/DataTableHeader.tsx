import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { AnimatePresence, motion, type Transition } from 'framer-motion';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import React from 'react';
import { cn } from '@/lib/utils';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { ScrollMask } from '../../ScrollMask';
import { DEFAULT_HEADER_HEIGHT } from '../DataTable.constants';
import type { DataTableColDef } from '../DataTable.types';
import { pinnedBoundaryClass, pinnedColumnStyle } from '../model/pinnedColumns';
import { DataTableTreeToggle } from './DataTableTreeToggle';

export interface DataTableHeaderProps<T extends GridValidRowModel = GridValidRowModel> {
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  gridTemplateColumns: string;
  columnHeaderHeight?: number;
  rowDividers?: boolean;
  hasHierarchy?: boolean;
  treeColIndex?: number;
  isExpandAllActive?: boolean;
  onToggleExpandAll?: () => void;
  resizingField?: string | null;
  onResizeStart?: (
    col: GridColDef<T> | DataTableColDef<T>,
    e: React.PointerEvent<HTMLDivElement>
  ) => void;
  onResizeKeyDown?: (
    col: GridColDef<T> | DataTableColDef<T>,
    e: React.KeyboardEvent<HTMLDivElement>
  ) => void;
  animated?: boolean;
  columnTransition?: Transition;
  horizontalNavigation?: {
    canNavigateLeft: boolean;
    canNavigateRight: boolean;
    onNavigateLeft: () => void;
    onNavigateRight: () => void;
    tourActive?: boolean;
  };
}

export const DataTableHeader = React.memo(function DataTableHeader<
  T extends GridValidRowModel = GridValidRowModel,
>({
  columns,
  gridTemplateColumns,
  columnHeaderHeight = DEFAULT_HEADER_HEIGHT,
  rowDividers = false,
  hasHierarchy = false,
  treeColIndex = -1,
  isExpandAllActive = false,
  onToggleExpandAll,
  resizingField,
  onResizeStart,
  onResizeKeyDown,
  animated = false,
  columnTransition,
  horizontalNavigation,
}: DataTableHeaderProps<T>) {
  const hasSelectionCol = columns[0]?.field === '__selection__';
  const headerCells = columns.map((col, colIdx) => {
    const isTreeCol = hasHierarchy && treeColIndex >= 0 && colIdx === treeColIndex;
    const isSelection = col.field === '__selection__';
    const isActions = col.field === 'actions';
    const isLastColumn = colIdx === columns.length - 1;
    const isAfterSelection = hasSelectionCol && colIdx === 1;
    const horizontalPaddingClass = isAfterSelection ? 'pl-2.5 pr-3' : 'px-3';
    const columnClassName = typeof col.headerClassName === 'string' ? col.headerClassName : undefined;
    const pinned = (col as DataTableColDef<T>).pinned;
    const pinnedStyle = pinnedColumnStyle(col);
    const pinnedBoundary = pinnedBoundaryClass(col);
    const navigationControl = pinnedBoundary && pinned === 'left' && horizontalNavigation?.canNavigateLeft ? (
      <UiTooltip
        text="Ver columnas anteriores"
        side="bottom"
        align="center"
        delay={150}
        suppressAfterClick
        closeOnScroll={false}
        disabled={horizontalNavigation.tourActive}
        triggerClassName="absolute inset-y-0 -right-7 z-[120] isolate inline-flex w-7 pointer-events-auto !cursor-pointer"
      >
        <ScrollMask
          direction="horizontal"
          fadeEdges="right"
          fadeSize="9px"
          dynamic={false}
          hideScrollbar
          width="100%"
          height="100%"
          className="h-full w-full"
          contentClassName="h-full w-full"
        >
          <button
            type="button"
            aria-label="Ver columnas anteriores"
            data-horizontal-navigation-tour-arrow="previous"
            onClick={event => {
              event.stopPropagation();
              horizontalNavigation.onNavigateLeft();
            }}
            onPointerDown={event => event.stopPropagation()}
            className="group/navigation relative z-[1] inline-flex h-full w-full !cursor-pointer items-center justify-center bg-[var(--datagrid-header-bg)] text-[var(--table-header-color)] opacity-100 transition-colors hover:bg-muted/60 hover:text-primary-color focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-primary/30"
          >
            <ChevronLeft className="size-4 shrink-0 transition-colors" strokeWidth={2.25} aria-hidden="true" />
          </button>
        </ScrollMask>
      </UiTooltip>
    ) : pinnedBoundary && pinned === 'right' && horizontalNavigation?.canNavigateRight ? (
      <UiTooltip
        text="Ver más columnas"
        side="bottom"
        align="center"
        delay={150}
        suppressAfterClick
        closeOnScroll={false}
        disabled={horizontalNavigation.tourActive}
        triggerClassName="absolute inset-y-0 -left-7 z-[120] isolate inline-flex w-7 pointer-events-auto !cursor-pointer"
      >
        <ScrollMask
          direction="horizontal"
          fadeEdges="left"
          fadeSize="9px"
          dynamic={false}
          hideScrollbar
          width="100%"
          height="100%"
          className="h-full w-full"
          contentClassName="h-full w-full"
        >
          <button
            type="button"
            aria-label="Ver más columnas"
            data-horizontal-navigation-tour-arrow="next"
            onClick={event => {
              event.stopPropagation();
              horizontalNavigation.onNavigateRight();
            }}
            onPointerDown={event => event.stopPropagation()}
            className="group/navigation relative z-[1] inline-flex h-full w-full !cursor-pointer items-center justify-center bg-[var(--datagrid-header-bg)] text-[var(--table-header-color)] opacity-100 transition-colors hover:bg-muted/60 hover:text-primary-color focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-primary/30"
          >
            <ChevronRight className="size-4 shrink-0 transition-colors" strokeWidth={2.25} aria-hidden="true" />
          </button>
        </ScrollMask>
      </UiTooltip>
    ) : null;
    const navigationPointerShield = navigationControl ? (
      <div
        aria-hidden="true"
        data-horizontal-navigation-pointer-shield
        className={cn(
          'absolute inset-y-0 z-[110] w-7 pointer-events-auto cursor-pointer bg-transparent',
          pinned === 'left' ? '-right-7' : '-left-7',
        )}
        onPointerDown={event => event.stopPropagation()}
        onClick={event => event.stopPropagation()}
      />
    ) : null;
    const canResize =
      (col as any).disableColumnResize !== true &&
      (col as any).resizable !== false &&
      !isSelection &&
      !isActions;

    const headerContent = col.renderHeader ? (
      <div
        className={cn(
          'w-full h-full flex items-center',
          (isActions || isSelection || col.headerAlign === 'center')
            ? 'justify-center'
            : col.headerAlign === 'right'
              ? 'justify-end'
              : 'justify-start'
        )}
      >
        {col.renderHeader({ colDef: col, field: col.field } as any)}
      </div>
    ) : isTreeCol ? (
      <div className="flex items-center w-full h-full min-w-0">
        <DataTableTreeToggle
          visible={true}
          isExpanded={isExpandAllActive}
          title={isExpandAllActive ? 'Colapsar todo' : 'Expandir todo'}
          onClick={onToggleExpandAll}
        />
        <div className="MuiDataGrid-columnHeaderTitle truncate flex-1 min-w-0">
          {col.headerName ?? col.field}
        </div>
      </div>
    ) : (
      <div className="MuiDataGrid-columnHeaderTitle truncate flex-1 min-w-0">
        {col.headerName ?? col.field}
      </div>
    );

    const resizeSeparator = canResize ? (
      <div
        role="separator"
        tabIndex={0}
        aria-orientation="vertical"
        aria-label={`Redimensionar columna ${col.headerName ?? col.field}`}
        className={cn(
          'MuiDataGrid-columnSeparator MuiDataGrid-columnSeparator--resizable absolute top-0 bottom-0 w-[14px] flex items-center justify-center cursor-col-resize select-none z-20 group/sep outline-none',
          isLastColumn ? 'right-0' : 'right-[-7px]',
          resizingField === col.field && 'MuiDataGrid-columnSeparator--resizing'
        )}
        onPointerDown={(e) => onResizeStart?.(col, e)}
        onKeyDown={(e) => onResizeKeyDown?.(col, e)}
        onClick={(e) => e.stopPropagation()}
      >
        <div
          className={cn(
            'w-[2px] h-3/5 rounded-full transition-all duration-150 pointer-events-none',
            resizingField === col.field
              ? 'bg-[#475569] dark:bg-slate-300 scale-y-110 opacity-100'
              : 'bg-transparent group-hover/header:bg-[var(--border-soft)] group-hover/sep:!bg-[#64748b] dark:group-hover/sep:!bg-slate-300 group-hover/sep:scale-y-110'
          )}
        />
      </div>
    ) : null;

    if (animated) {
      return (
        <motion.div
          key={col.field}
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
          className={cn(
            'MuiDataGrid-columnHeader group/header relative h-full flex items-center overflow-visible box-border',
            columnClassName,
            pinned && 'data-table-pinned-header sticky !z-[65]',
            pinnedBoundary,
            !(isActions || isSelection) && horizontalPaddingClass,
            resizingField === col.field ? 'z-30' : 'hover:z-20',
            (isActions || isSelection) && 'justify-center'
          )}
        >
          {headerContent}
          {resizeSeparator}
          {navigationPointerShield}
          {navigationControl}
        </motion.div>
      );
    }

    return (
      <div
        key={col.field}
        data-field={col.field}
        style={pinnedStyle}
        className={cn(
          'MuiDataGrid-columnHeader group/header relative h-full flex items-center overflow-visible box-border',
          columnClassName,
          pinned && 'data-table-pinned-header sticky !z-[65]',
          pinnedBoundary,
          !(isActions || isSelection) && horizontalPaddingClass,
          resizingField === col.field ? 'z-30' : 'hover:z-20',
          (isActions || isSelection) && 'justify-center'
        )}
      >
        {headerContent}
        {resizeSeparator}
        {navigationPointerShield}
        {navigationControl}
      </div>
    );
  });

  return (
    <div
      role="row"
      className="MuiDataGrid-columnHeaders group recursive-flex-table-header sticky top-0 z-[60] isolate shrink-0 w-full select-none bg-[var(--datagrid-header-bg)] shadow-none"
      style={{
        display: 'grid',
        gridTemplateColumns,
        minHeight: `${columnHeaderHeight}px`,
        height: `${columnHeaderHeight}px`,
      }}
    >
      {animated ? (
        <AnimatePresence initial={false} mode="popLayout">
          {headerCells}
        </AnimatePresence>
      ) : (
        headerCells
      )}
      {rowDividers && (
        <div
          aria-hidden="true"
          className="absolute bottom-0 inset-x-2.5 z-[80] h-px pointer-events-none bg-gradient-to-r from-transparent via-border-soft to-transparent"
        />
      )}
    </div>
  );
}) as <T extends GridValidRowModel>(props: DataTableHeaderProps<T>) => React.ReactElement | null;
