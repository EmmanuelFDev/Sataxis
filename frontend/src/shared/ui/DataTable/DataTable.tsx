import { cn } from '@/lib/utils';
import { useContainerQuery } from '@/shared/hooks/useContainerQuery';
import type { GridValidRowModel } from '@mui/x-data-grid';
import type { Transition } from 'framer-motion';
import { useEffect, useMemo, useRef, useState } from 'react';
import { ScrollMask } from '../ScrollMask';
import { CustomNoRowsOverlay } from '../DataGrid/components/CustomNoRowsOverlay';
import { DEFAULT_TABLE_LOADING_VARIANT } from '../tableLoading.config';
import {
  DEFAULT_HEADER_HEIGHT,
  DEFAULT_ROW_HEIGHT,
} from './DataTable.constants';
import type { DataTableProps } from './DataTable.types';
import { DataTableBody } from './components/DataTableBody';
import { DataTableHeader } from './components/DataTableHeader';
import { buildVisibleRows } from './model/buildVisibleRows';
import { useColumnModel } from './model/useColumnModel';
import { useExpansionModel } from './model/useExpansionModel';
import { useGroupingModel } from './model/useGroupingModel';
import { applyPinnedColumnLayout, pinnedColumnsWidth } from './model/pinnedColumns';
import { useSelectionModel } from './model/useSelectionModel';
import { useColumnResize } from './resize/useColumnResize';
import { DataTableViewport } from './viewport/DataTableViewport';
import { HorizontalViewportScrollbar } from './viewport/HorizontalViewportScrollbar';
import { useHorizontalViewportNavigation } from './viewport/useHorizontalViewportNavigation';
import { useHorizontalNavigationTour } from './viewport/useHorizontalNavigationTour';
import { useMiddleButtonAutoScroll } from './viewport/useMiddleButtonAutoScroll';
import { hasWrappedTextColumns } from './wrapTextColumns';
export type * from './DataTable.types';

/** Adaptador de compatibilidad para transforms legacy */
export function horizontalTransformTemplate(_: unknown, generatedTransform: string): string {
  if (!generatedTransform || generatedTransform === 'none') return 'none';
  const clean = generatedTransform
    .replace(/translate3d\(([^,]+),\s*[^,]+,\s*([^)]+)\)/g, 'translate3d($1, 0px, $2)')
    .replace(/translate\(([^,]+),\s*[^)]+\)/g, 'translate($1, 0px)')
    .replace(/scale\([^)]+\)/g, '')
    .trim();
  return clean || 'none';
}

function defaultGetRowId<T>(row: T): string | number {
  return (row as any).id ?? (row as any)._id ?? String(row);
}

export function DataTable<T extends GridValidRowModel = GridValidRowModel>({
  rows,
  columns,
  getRowId = defaultGetRowId,
  virtualization = 'auto',
  getChildren,
  selected = null,
  rowGrouping,
  onRowClick,
  onRowDoubleClick,
  defaultExpanded = false,
  expandedRows,
  onExpandedRowsChange,
  expandedRowIds,
  onExpandedRowIdsChange,
  rowHeight = DEFAULT_ROW_HEIGHT,
  columnHeaderHeight = DEFAULT_HEADER_HEIGHT,
  showColumnHeaders = true,
  loading = false,
  loadingVariant = DEFAULT_TABLE_LOADING_VARIANT,
  scrollMask = false,
  rowDividers = true,
  disableHorizontalScroll = false,
  horizontalNavigation = 'native',
  horizontalNavigationTour,
  scrollToEndOnColumnAdd = false,
  size = 'full',
  emphasizedHeader = false,
  className = '',
  search,
  getRowClassName,
  groupHeadersWithColumns,
  withTableHeaders,
  stickyGroupHeaders = true,
  animated,
  slots,
}: DataTableProps<T>) {
  const resolvedRowHeight = hasWrappedTextColumns(columns) ? 'auto' : rowHeight;
  const groupHeadersIncludeColumns = Boolean(
    groupHeadersWithColumns ??
    withTableHeaders ??
    rowGrouping?.groupHeadersWithColumns ??
    rowGrouping?.withTableHeaders
  );
  const hasGlobalColumnHeaders = Boolean(
    showColumnHeaders && (!rowGrouping || !groupHeadersIncludeColumns)
  );

  // Detección de jerarquía
  const hasHierarchy = useMemo(
    () => Boolean(getChildren && rows.some((row) => {
      const children = getChildren(row);
      return Array.isArray(children) && children.length > 0;
    })),
    [getChildren, rows]
  );

  // ResizeObserver solo para observar ancho si existen columnas responsive
  const [containerRef, , containerDimensions] = useContainerQuery<HTMLDivElement>();
  const scrollElementRef = useRef<HTMLDivElement | null>(null);
  const horizontalFeedbackTimerRef = useRef<number | null>(null);
  const [showHorizontalScrollFeedback, setShowHorizontalScrollFeedback] = useState(false);
  const [horizontalNavigationTourActive, setHorizontalNavigationTourActive] = useState(false);
  const previousColumnFieldsRef = useRef<Set<string> | null>(null);
  const hasLoadedColumnBaselineRef = useRef(false);
  const pendingColumnAdditionScrollRef = useRef(false);
  const usesHorizontalViewport = !disableHorizontalScroll && horizontalNavigation === 'viewport';
  const middleButtonAutoScroll = useMiddleButtonAutoScroll(
    scrollElementRef,
    usesHorizontalViewport,
  );
  const layoutColumns = useMemo(
    () => usesHorizontalViewport ? applyPinnedColumnLayout(columns) : columns,
    [columns, usesHorizontalViewport],
  );

  // Redimensionado de columnas
  const { columnWidths, resizingField, handleResizeStart, handleResizeKeyDown } =
    useColumnResize<T>({ containerRef });

  // Modelo de columnas
  const {
    effectiveColumns,
    gridTemplateColumns,
    minimumTableWidth,
    hasResponsiveColumns,
    treeColIndex,
    firstContentColIndex,
    isFieldVisible,
  } = useColumnModel<T>({
    columns: layoutColumns,
    containerWidth: containerDimensions.width,
    disableHorizontalScroll,
    columnWidths,
    hasHierarchy,
  });

  const shouldAnimate = animated ?? hasResponsiveColumns;
  const horizontalViewport = useHorizontalViewportNavigation(
    scrollElementRef,
    usesHorizontalViewport,
    `${gridTemplateColumns}:${minimumTableWidth}:${containerDimensions.width}`,
  );
  const leftPinnedWidth = usesHorizontalViewport ? pinnedColumnsWidth(effectiveColumns, 'left') : 0;
  const rightPinnedWidth = usesHorizontalViewport ? pinnedColumnsWidth(effectiveColumns, 'right') : 0;
  const showsViewportNoRowsOverlay = usesHorizontalViewport && !loading && rows.length === 0;
  const NoRowsComponent = slots?.noRowsOverlay ?? CustomNoRowsOverlay;

  useHorizontalNavigationTour({
    enabled: usesHorizontalViewport && (horizontalNavigationTour?.enabled ?? true),
    storageKey: horizontalNavigationTour?.storageKey,
    ready: !loading
      && rows.length > 0
      && (horizontalViewport.canNavigateLeft || horizontalViewport.canNavigateRight),
    rootElementRef: containerRef,
    setScrollbarVisible: setShowHorizontalScrollFeedback,
    setTourActive: setHorizontalNavigationTourActive,
  });

  useEffect(() => () => {
    if (horizontalFeedbackTimerRef.current !== null) {
      window.clearTimeout(horizontalFeedbackTimerRef.current);
    }
  }, []);

  useEffect(() => {
    const currentFields = new Set(columns.map(column => column.field));
    const previousFields = previousColumnFieldsRef.current;
    const addedColumn = previousFields !== null
      && [...currentFields].some(field => !previousFields.has(field));
    previousColumnFieldsRef.current = currentFields;

    if (!hasLoadedColumnBaselineRef.current) {
      if (!loading) hasLoadedColumnBaselineRef.current = true;
      return;
    }
    if (scrollToEndOnColumnAdd && addedColumn) {
      pendingColumnAdditionScrollRef.current = true;
    }
    if (!scrollToEndOnColumnAdd || loading || !pendingColumnAdditionScrollRef.current) return;

    const frame = window.requestAnimationFrame(() => {
      const element = scrollElementRef.current;
      pendingColumnAdditionScrollRef.current = false;
      if (!element) return;
      const maximum = Math.max(0, element.scrollWidth - element.clientWidth);
      if (maximum <= 4) return;

      element.scrollTo({ left: maximum, behavior: 'smooth' });
      if (usesHorizontalViewport) {
        setShowHorizontalScrollFeedback(true);
        if (horizontalFeedbackTimerRef.current !== null) {
          window.clearTimeout(horizontalFeedbackTimerRef.current);
        }
        horizontalFeedbackTimerRef.current = window.setTimeout(() => {
          setShowHorizontalScrollFeedback(false);
          horizontalFeedbackTimerRef.current = null;
        }, 1600);
      }
    });

    return () => window.cancelAnimationFrame(frame);
  }, [columns, gridTemplateColumns, loading, scrollToEndOnColumnAdd, usesHorizontalViewport]);

  const navigateHorizontal = (direction: 'left' | 'right') => {
    horizontalViewport.navigate(direction);
    setShowHorizontalScrollFeedback(true);
    if (horizontalFeedbackTimerRef.current !== null) {
      window.clearTimeout(horizontalFeedbackTimerRef.current);
    }
    horizontalFeedbackTimerRef.current = window.setTimeout(() => {
      setShowHorizontalScrollFeedback(false);
      horizontalFeedbackTimerRef.current = null;
    }, 1600);
  };

  const columnTransition = useMemo<Transition>(() => {
    if (!shouldAnimate) {
      return { duration: 0 };
    }
    return {
      opacity: { duration: 0.22, ease: 'easeOut' },
    };
  }, [shouldAnimate]);

  // Modelo de expansión
  const {
    isExpanded,
    toggleRow,
    toggleExpandAll,
    isExpandAllActive,
  } = useExpansionModel<T>({
    rows,
    getRowId,
    getChildren,
    defaultExpanded,
    expandedRows,
    onExpandedRowsChange,
    expandedRowIds,
    onExpandedRowIdsChange,
  });

  // Modelo de agrupación
  const { collapsedGroups, toggleGroup } = useGroupingModel<T>({
    rowGrouping,
  });

  // Modelo de selección simple y masiva
  const {
    isSelected,
    handleRowClick,
    handleRowDoubleClick,
  } = useSelectionModel<T>({
    selected,
    onRowClick,
    onRowDoubleClick,
    getRowId,
  });

  // Construcción pura de filas visibles
  const visibleRows = useMemo(
    () =>
      buildVisibleRows<T>({
        rows,
        getRowId,
        getChildren,
        isExpanded,
        rowGrouping,
        collapsedGroups,
      }),
    [rows, getRowId, getChildren, isExpanded, rowGrouping, collapsedGroups]
  );

  const scrollViewportClassName = cn(
    'flex-1 min-h-0 w-full relative flex flex-col',
    disableHorizontalScroll
      ? 'overflow-y-auto overflow-x-hidden'
      : 'overflow-auto',
  );

  const handleViewportKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (!usesHorizontalViewport || event.target !== event.currentTarget || event.altKey || event.ctrlKey || event.metaKey) return;
    if (event.key === 'ArrowLeft') {
      event.preventDefault();
      navigateHorizontal('left');
    }
    if (event.key === 'ArrowRight') {
      event.preventDefault();
      navigateHorizontal('right');
    }
  };

  const isWithinHorizontalScrollLane = (target: EventTarget | null) => !(
    target instanceof Element
    && target.closest('.data-table-pinned-header, .data-table-pinned-cell') !== null
  );

  const handleViewportWheel = (event: React.WheelEvent<HTMLDivElement>) => {
    if (!usesHorizontalViewport || !isWithinHorizontalScrollLane(event.target)) return;
    const horizontalDelta = Math.abs(event.deltaX) > Math.abs(event.deltaY)
      ? event.deltaX
      : event.shiftKey
        ? event.deltaY
        : 0;
    if (horizontalDelta === 0) return;
    const maximumScrollLeft = Math.max(0, event.currentTarget.scrollWidth - event.currentTarget.clientWidth);
    const nextScrollLeft = Math.min(
      maximumScrollLeft,
      Math.max(0, event.currentTarget.scrollLeft + horizontalDelta),
    );
    if (nextScrollLeft === event.currentTarget.scrollLeft) return;
    event.preventDefault();
    event.currentTarget.scrollLeft = nextScrollLeft;
  };

  const handleViewportMouseDown = (event: React.MouseEvent<HTMLDivElement>) => {
    if (!isWithinHorizontalScrollLane(event.target)) return;
    middleButtonAutoScroll.handleMouseDown(event);
  };

  const viewportContent = (
    <div
      className="relative flex-1 flex flex-col"
      style={{ width: disableHorizontalScroll ? '100%' : `max(100%, ${minimumTableWidth}px)` }}
    >
      {/* Encabezados globales sticky */}
      {hasGlobalColumnHeaders && (
        <DataTableHeader<T>
          columns={effectiveColumns}
          gridTemplateColumns={gridTemplateColumns}
          columnHeaderHeight={columnHeaderHeight}
          rowDividers={rowDividers}
          hasHierarchy={hasHierarchy}
          treeColIndex={treeColIndex}
          isExpandAllActive={isExpandAllActive}
          onToggleExpandAll={toggleExpandAll}
          resizingField={resizingField}
          onResizeStart={handleResizeStart}
          onResizeKeyDown={handleResizeKeyDown}
          animated={shouldAnimate}
          columnTransition={columnTransition}
          horizontalNavigation={usesHorizontalViewport ? {
            canNavigateLeft: horizontalViewport.canNavigateLeft,
            canNavigateRight: horizontalViewport.canNavigateRight,
            onNavigateLeft: () => navigateHorizontal('left'),
            onNavigateRight: () => navigateHorizontal('right'),
            tourActive: horizontalNavigationTourActive,
          } : undefined}
        />
      )}

      {/* Cuerpo y Viewport */}
      <DataTableBody<T>
        loading={loading}
        loadingVariant={loadingVariant}
        rowsCount={rows.length}
        search={search}
        slots={slots}
        columns={effectiveColumns}
        gridTemplateColumns={gridTemplateColumns}
        rowHeight={resolvedRowHeight}
        rowDividers={rowDividers}
        suppressNoRowsOverlay={showsViewportNoRowsOverlay}
      >
        <DataTableViewport<T>
          visibleRows={visibleRows}
          columns={effectiveColumns}
          gridTemplateColumns={gridTemplateColumns}
          treeColIndex={treeColIndex}
          firstContentColIndex={firstContentColIndex}
          rowHeight={resolvedRowHeight}
          isSelected={isSelected}
          getRowClassName={getRowClassName}
          rowDividers={rowDividers}
          onRowClick={handleRowClick}
          onRowDoubleClick={handleRowDoubleClick}
          onToggleTree={toggleRow}
          onToggleGroup={toggleGroup}
          withTableHeaders={groupHeadersIncludeColumns}
          stickyGroupTop={hasGlobalColumnHeaders ? columnHeaderHeight : 0}
          stickyGroupHeaders={stickyGroupHeaders}
          virtualization={virtualization}
          scrollElementRef={scrollElementRef}
          isFieldVisible={isFieldVisible}
          animated={shouldAnimate}
          columnTransition={columnTransition}
        />
      </DataTableBody>
    </div>
  );

  return (
    <div
      ref={containerRef}
      aria-busy={loading}
      className={cn(
        'MuiDataGrid-root relative flex flex-col w-full h-full min-h-0 overflow-hidden select-text text-primary-color font-normal',
        size === 'sm' ? 'sharedDataGridSm' : 'sharedDataGridFull',
        emphasizedHeader && 'sharedDataTableHeaderEmphasized',
        usesHorizontalViewport && 'data-table-horizontal-viewport',
        className
      )}
    >
      {usesHorizontalViewport && horizontalViewport.canNavigateLeft && leftPinnedWidth > 0 ? (
        <div
          aria-hidden="true"
          className="data-table-horizontal-shadow data-table-horizontal-shadow-left"
          style={{ left: leftPinnedWidth }}
        />
      ) : null}
      {usesHorizontalViewport && horizontalViewport.canNavigateRight && rightPinnedWidth > 0 ? (
        <div
          aria-hidden="true"
          className="data-table-horizontal-shadow data-table-horizontal-shadow-right"
          style={{ right: rightPinnedWidth }}
        />
      ) : null}
      {usesHorizontalViewport ? (
        <>
          <div
            ref={scrollElementRef}
            className="data-table-horizontal-scroll-region relative flex flex-1 min-h-0 w-full flex-col overflow-x-hidden overflow-y-auto overscroll-x-contain focus-visible:outline-none"
            tabIndex={0}
            role="region"
            aria-label="Tabla con navegación horizontal de columnas"
            onKeyDown={handleViewportKeyDown}
            onWheel={handleViewportWheel}
            onMouseDown={handleViewportMouseDown}
            onAuxClick={middleButtonAutoScroll.handleAuxClick}
          >
            {viewportContent}
          </div>
          <HorizontalViewportScrollbar
            scrollElementRef={scrollElementRef}
            leftInset={leftPinnedWidth}
            rightInset={rightPinnedWidth}
            forceVisible={showHorizontalScrollFeedback
              || middleButtonAutoScroll.active}
          />
          {showsViewportNoRowsOverlay ? (
            <div
              data-testid="data-table-viewport-empty-overlay"
              className="absolute inset-x-0 bottom-0 z-[70] flex min-h-0 items-stretch overflow-hidden"
              style={{ top: hasGlobalColumnHeaders ? columnHeaderHeight : 0 }}
            >
              <NoRowsComponent search={search} />
            </div>
          ) : null}
        </>
      ) : scrollMask ? (
        <ScrollMask
          direction={disableHorizontalScroll ? 'vertical' : 'both'}
          fadeEdges="both"
          fadeSize="24px"
          height="100%"
          className={scrollViewportClassName}
          contentClassName="min-h-full flex flex-col w-full"
        >
          <div ref={scrollElementRef} className="w-full h-full flex flex-col">
            {viewportContent}
          </div>
        </ScrollMask>
      ) : (
        <div
          ref={scrollElementRef}
          className={scrollViewportClassName}
        >
          {viewportContent}
        </div>
      )}
    </div>
  );
}
