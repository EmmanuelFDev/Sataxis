import type { GridValidRowModel } from '@mui/x-data-grid';
import { SlidersHorizontal } from 'lucide-react';
import { useMemo } from 'react';
import { cn } from '@/lib/utils';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { BreadcrumbActionGroup, BreadcrumbActions } from '../../Breadcrumbs/Breadcrumbs';
import { SplitDetailContainer } from '../SplitDetailContainer';
import { SplitLayoutContext } from '../SplitLayoutContext';
import { SplitListView } from '../SplitListView';
import { SplitFilterBar } from '../components/SplitFilterBar';
import { SplitFilterDrawer } from '../components/SplitFilterDrawer';
import { TableSelectionProvider, TableSelectionFloatingBar } from '../../TableSelection';
import { useSplitLayoutCore } from '../hooks/useSplitLayoutCore';
import { CreateActionButton } from '../../Buttons/CreateActionButton';
import type { SplitLayoutProps } from '../types';

/**
 * Layout Especializado: Modo Fullscreen ('fullscreen').
 * Responsabilidad Única: Grilla completa que navega y transmuta la página completa a vista de detalle.
 */
export function FullscreenSplitLayout<T extends GridValidRowModel>(props: SplitLayoutProps<T>) {
  const {
    getRowId,
    manager,
    createSlot,
    refreshSlot,
    breadcrumbActionsSlot,
    rowSpacing = 0,
    searchPlaceholder = 'Buscar...',
    listHeaderActions,
    paginationMode = 'normal',
    pageHeader,
    onExpandNavigate,
    expandedMaxWidth = 'extra-wide',
    modalHeight = 'standard',
    getChildren,
    defaultExpanded,
    enableItemNavigation = true,
    showNavigationInDetailHeader = false,
    renderItemNavigation,
    selectedBatchIds,
    onSelectedBatchIdsChange,
    selectionActions,
  } = props;

  const core = useSplitLayoutCore<T>(props);
  const isNavigated = core.isNavigatedView || Boolean(core.effectiveSelected || core.effectiveIsCreating);

  const mobileBreadcrumbActions = useMemo(() => {
    const hasFilterOrSearch = Boolean(core.onSearchChange || core.effectiveSearchSlot || core.effectiveFilterSlot);

    return (
      <BreadcrumbActionGroup>
        {breadcrumbActionsSlot}
        {core.showCreateAction && core.createActionConfig && (
          <CreateActionButton
            {...core.createActionConfig}
            onClick={core.handleOpenCreate}
          />
        )}
        {hasFilterOrSearch && (
          <TooltipIconButton
            size="xs"
            tooltipText={core.isFilterDrawerOpen ? 'Ocultar filtros' : 'Buscar y filtrar'}
            onClick={core.toggleFilterDrawer}
            className={cn(
              'md:hidden relative transition-all duration-150',
              core.isFilterDrawerOpen && 'bg-transparent text-primary-color font-medium'
            )}
          >
            <div className="relative flex items-center justify-center">
              <SlidersHorizontal className="size-4 shrink-0" />
              {core.isFilterActive && (
                <span className="absolute -top-1 -right-1 size-1.5 rounded-full bg-blue-500 ring-2 ring-white dark:ring-zinc-900" />
              )}
            </div>
          </TooltipIconButton>
        )}
        <div className="md:hidden flex items-center gap-1">
          {core.effectiveActionsSlot}
          {refreshSlot}
        </div>
      </BreadcrumbActionGroup>
    );
  }, [
    core.onSearchChange,
    breadcrumbActionsSlot,
    core.showCreateAction,
    core.createActionConfig,
    core.handleOpenCreate,
    core.effectiveSearchSlot,
    core.effectiveFilterSlot,
    core.isFilterDrawerOpen,
    core.toggleFilterDrawer,
    core.isFilterActive,
    core.effectiveActionsSlot,
    refreshSlot,
  ]);

  return (
    <TableSelectionProvider
      enabled={core.isMultiSelectionActive}
      items={core.rows}
      getItemId={getRowId}
      getChildren={getChildren}
      selectedIds={selectedBatchIds}
      defaultSelectedIds={[]}
      onSelectedIdsChange={onSelectedBatchIdsChange}
      isRowSelectable={core.isRowSelectable}
      getRowSelectableReason={core.getRowSelectableReason}
    >
      <SplitLayoutContext.Provider value={core.contextValue}>
        {/* Acciones en Breadcrumbs para Mobile cuando está en listado */}
        {!isNavigated && (
          <BreadcrumbActions title={core.breadcrumbTitle}>
            {mobileBreadcrumbActions}
          </BreadcrumbActions>
        )}

        {/* Page Header (solo visible en listado) */}
        {!isNavigated && pageHeader}

        {/* Cajón Desplegable para Mobile (< md) */}
        {!isNavigated && (
          <SplitFilterDrawer
            isOpen={core.isFilterDrawerOpen}
            search={core.search}
            onSearchChange={core.onSearchChange}
            searchPlaceholder={searchPlaceholder}
            searchSlot={core.effectiveSearchSlot}
            filterSlot={core.effectiveFilterSlot}
            className="md:hidden"
          />
        )}

        {/* Barra superior de Filtros y Búsqueda */}
        {!isNavigated && (
          <SplitFilterBar
            filterSlot={core.effectiveFilterSlot}
            searchSlot={core.effectiveSearchSlot}
            actionsSlot={core.effectiveActionsSlot}
            search={core.search}
            onSearchChange={core.onSearchChange}
            searchPlaceholder={searchPlaceholder}
            hideOnMobile={true}
          >
            {refreshSlot}
          </SplitFilterBar>
        )}

        <div className="flex-1 min-h-0 border border-transparent overflow-hidden flex flex-col">
          {!isNavigated ? (
            <SplitListView<T>
              rowHeight={props.rowHeight}
              rows={core.rows}
              columns={core.effectiveColumns}
              getRowId={getRowId}
              total={core.total}
              page={core.page}
              pageSize={core.pageSize}
              onPageChange={core.onPageChange}
              selected={core.effectiveSelected}
              onSelect={core.effectiveOnSelect}
              onRowClick={props.onRowClick}
              showDetail={false}
              isInlineSplit={false}
              listWidth="1/3"
              showListHeader={false}
              headerLabel={core.effectiveTitle}
              search={core.search}
              onSearchChange={core.onSearchChange}
              searchPlaceholder={searchPlaceholder}
              refreshSlot={null}
              listHeaderActions={listHeaderActions}
              rowSpacing={rowSpacing}
              showColumnHeaders={core.effectiveShowColumnHeaders}
              loading={core.loading}
              loadingVariant={core.loadingVariant}
              layoutMode="fullscreen"
              paginationMode={paginationMode}
              setIsNavigatedView={core.setIsNavigatedView}
              setIsMaximized={core.setIsMaximized}
              getChildren={core.getChildren}
              rowGrouping={core.rowGrouping}
              showPagination={core.showPagination}
              expandedRowIds={core.expandedRowIds}
              onExpandedRowIdsChange={core.onExpandedRowIdsChange}
              defaultExpanded={defaultExpanded}
              expandedRows={core.selection.expandedRows}
              onExpandedRowsChange={core.selection.setExpandedRows}
              animated={props.animated}
              getRowClassName={props.getRowClassName}
            />
          ) : (
            <SplitDetailContainer<T>
              selected={core.effectiveSelected}
              isCreating={core.effectiveIsCreating}
              isEditing={manager?.isEditing ?? false}
              editSlot={core.effectiveEditSlot}
              createSlot={createSlot}
              panelTitle={core.panelTitle}
              breadcrumbTitle={core.breadcrumbTitle}
              isNavigatedView={true}
              isMaximized={true}
              expandedMaxWidth={expandedMaxWidth}
              modalHeight={modalHeight}
              detailActions={core.detailActions}
              layoutMode="fullscreen"
              showNavigationInDetailHeader={showNavigationInDetailHeader}
              enableItemNavigation={enableItemNavigation}
              renderItemNavigation={renderItemNavigation}
              globalTotal={core.selection.globalTotal}
              hasPrevious={core.selection.hasPrevious}
              hasNext={core.selection.hasNext}
              handleNavigatePrevious={core.selection.handleNavigatePrevious}
              handleNavigateNext={core.selection.handleNavigateNext}
              currentIndex={core.selection.currentIndex}
              globalIndex={core.selection.globalIndex}
              page={core.page}
              pageSize={core.pageSize}
              flattenedRowsLength={core.selection.flattenedRows.length}
              loading={core.loading}
              isNavigatingCrossPage={core.selection.isNavigatingCrossPage}
              onExpandNavigate={onExpandNavigate}
              setIsNavigatedView={core.setIsNavigatedView}
              setIsMaximized={core.setIsMaximized}
              onCloseDetail={core.handleCloseDetail}
              onBackFromNavigatedView={core.handleBackFromNavigatedView}
              hasTabs={core.hasTabs}
              detailHeaderBorder={core.detailHeaderBorder}
              detailHeaderNoBottomPadding={core.detailHeaderNoBottomPadding}
              detailHeaderClassName={core.detailHeaderClassName}
              detailHeaderHeight={core.detailHeaderHeight}
            />
          )}
        </div>

        {/* Acciones flotantes de selección múltiple */}
        {selectionActions && core.isMultiSelectionActive && !isNavigated && (
          <TableSelectionFloatingBar
            actions={selectionActions}
          />
        )}
      </SplitLayoutContext.Provider>
    </TableSelectionProvider>
  );
}
