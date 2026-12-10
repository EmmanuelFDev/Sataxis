import type { GridValidRowModel } from '@mui/x-data-grid';
import { SlidersHorizontal } from 'lucide-react';
import { useContext, useMemo } from 'react';
import { cn } from '@/lib/utils';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { BreadcrumbActionGroup, BreadcrumbActions } from '../../Breadcrumbs/Breadcrumbs';
import { TableSelectionFloatingBar, TableSelectionProvider } from '../../TableSelection';
import { ActionContextMenu } from '../../ActionContextMenu';
import { SplitDetailContainer } from '../SplitDetailContainer';
import { SplitLayoutContext } from '../SplitLayoutContext';
import { SplitListView } from '../SplitListView';
import { SplitFilterBar } from '../components/SplitFilterBar';
import { SplitFilterDrawer } from '../components/SplitFilterDrawer';
import { useSplitLayoutCore } from '../hooks/useSplitLayoutCore';
import { CreateActionButton } from '../../Buttons/CreateActionButton';
import type { SplitLayoutProps } from '../types';

/**
 * Layout Especializado: Modo Drawer ('drawer').
 * Responsabilidad Única: Grilla completa a ancho total + Panel Drawer lateral emergente (Slide-Over).
 */
export function DrawerSplitLayout<T extends GridValidRowModel>(props: SplitLayoutProps<T>) {
  const {
    getRowId,
    manager,
    createSlot,
    refreshSlot,
    breadcrumbActionsSlot,
    rowSpacing = 0,
    searchPlaceholder = 'Buscar...',
    filterBarVariant = 'default',
    listHeaderActions,
    paginationMode = 'normal',
    pageHeader,
    onExpandNavigate,
    expandedMaxWidth = 'extra-wide',
    modalHeight = 'standard',
    drawerWidth,
    drawerStorageKey,
    entitySingular,
    getChildren,
    defaultExpanded,
    enableItemNavigation = true,
    showNavigationInDetailHeader = false,
    renderItemNavigation,
    selectionActions,
    selectionActionsMenuSide,
    selectionActionsButtonLabel,
    collapseSelectionActionsToCommand,
  } = props;

  const parentLayout = useContext(SplitLayoutContext);
  const core = useSplitLayoutCore<T>(props);

  const mobileBreadcrumbActions = useMemo(() => {
    const hasFilterOrSearch = Boolean(core.onSearchChange || core.effectiveSearchSlot || core.effectiveFilterSlot);
    const hasSelectionActions = Boolean(
      (core.selectionActionsDisplay === 'context-header-menu' || core.selectionActionsDisplay === 'both') &&
      core.selectionActions
    );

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
        {hasSelectionActions && (
          <ActionContextMenu actions={core.selectionActions} side={selectionActionsMenuSide} showSelectionHeader />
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
    core.selectionActionsDisplay,
    core.selectionActions,
    selectionActionsMenuSide,
    core.effectiveActionsSlot,
    refreshSlot,
  ]);

  return (
    <TableSelectionProvider
      enabled={core.isMultiSelectionActive}
      items={core.rows}
      getItemId={getRowId}
      getChildren={getChildren}
      selectedIds={core.effectiveBatchIds}
      defaultSelectedIds={[]}
      onSelectedIdsChange={core.handleSelectedBatchIdsChange}
      isRowSelectable={core.isRowSelectable}
      getRowSelectableReason={core.getRowSelectableReason}
    >
      <SplitLayoutContext.Provider value={core.contextValue}>
        {/* Un drawer anidado conserva el encabezado de la ficha contenedora.
            Sus acciones y controles se presentan en el propio panel. */}
        {!parentLayout && !core.isNavigatedView && (
          <BreadcrumbActions title={core.breadcrumbTitle}>
            {mobileBreadcrumbActions}
          </BreadcrumbActions>
        )}

        {/* Page Header */}
        {!core.isNavigatedView && pageHeader}

        {parentLayout && !core.isNavigatedView && (
          <SplitFilterBar
            variant={filterBarVariant}
            actionsSlot={mobileBreadcrumbActions}
            hideOnMobile={false}
            className="md:hidden"
          />
        )}

        {/* Cajón Desplegable para Mobile (< md) */}
        {!core.isNavigatedView && (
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

        {/* Barra superior de Filtros y Búsqueda para Desktop (>= md) */}
        {!core.isNavigatedView && (
          <SplitFilterBar
            variant={filterBarVariant}
            filterSlot={core.effectiveFilterSlot}
            searchSlot={core.effectiveSearchSlot}
            actionsSlot={
              <div className="flex items-center gap-1.5">
                {(core.selectionActionsDisplay === 'context-header-menu' ||
                  core.selectionActionsDisplay === 'both') && (
                    <ActionContextMenu actions={core.selectionActions} side={selectionActionsMenuSide} showSelectionHeader />
                  )}
                {core.effectiveActionsSlot}
              </div>
            }
            search={core.search}
            onSearchChange={core.onSearchChange}
            searchPlaceholder={searchPlaceholder}
            hideOnMobile={true}
          >
            {refreshSlot}
          </SplitFilterBar>
        )}

        {/* Grilla Principal */}
        <div className="flex-1 min-h-0 border border-transparent overflow-hidden flex flex-col">
          <div className="flex flex-1 min-h-0">
            {!core.isMaximized && !core.isNavigatedView && (
              <SplitListView<T>
                rowHeight={props.rowHeight}
                rows={core.rows}
                columns={core.effectiveColumns}
                getRowId={getRowId}
                total={core.total}

                hiddenCount={core.hiddenCount}
                onClearFilters={core.onClearFilters}
                entitySingular={core.entitySingular}
                entityPlural={core.entityPlural}
                page={core.page}
                pageSize={core.pageSize}
                onPageChange={core.onPageChange}
                selected={core.effectiveSelected}
                onSelect={core.effectiveOnSelect}
                showDetail={core.showDetail}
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
                layoutMode="drawer"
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
                disableHorizontalScroll={props.disableHorizontalScroll}
                getRowClassName={props.getRowClassName}
              />
            )}

            {/* Slide-Over Drawer Container */}
            {(core.showDetail || core.isNavigatedView) && (
              <SplitDetailContainer<T>
                selected={core.effectiveSelected}
                isCreating={core.effectiveIsCreating}
                isEditing={manager?.isEditing ?? false}
                editSlot={core.effectiveEditSlot}
                createSlot={createSlot}
                panelTitle={core.panelTitle}
                breadcrumbTitle={core.breadcrumbTitle}
                isNavigatedView={core.isNavigatedView}
                isMaximized={core.isMaximized}
                expandedMaxWidth={expandedMaxWidth}
                modalHeight={modalHeight}
                drawerWidth={drawerWidth}
                drawerStorageKey={drawerStorageKey}
                entitySingular={entitySingular}
                detailActions={core.detailActions}
                layoutMode="drawer"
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
        </div>

        {/* Acciones flotantes de selección múltiple */}
        {(core.selectionActionsDisplay === 'floating' || core.selectionActionsDisplay === 'both') &&
          selectionActions &&
          core.isMultiSelectionActive &&
          !core.showDetail && (
          <TableSelectionFloatingBar
            actions={selectionActions}
            actionsButtonLabel={selectionActionsButtonLabel}
            collapseActionsToCommand={collapseSelectionActionsToCommand}
          />
        )}
      </SplitLayoutContext.Provider>
    </TableSelectionProvider>
  );
}
