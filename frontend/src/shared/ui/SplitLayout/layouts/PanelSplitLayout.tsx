import { cn } from '@/lib/utils';
import type { GridValidRowModel } from '@mui/x-data-grid';
import { ChevronDown, ChevronUp, FileText, Minimize2, Plus, SlidersHorizontal, X } from 'lucide-react';
import { useCallback, useMemo } from 'react';
import { SidePanel } from '@/shared/context/SidePanelContext';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { useKeyboardShortcuts } from '@/shared/hooks/useKeyboardShortcuts';
import { BreadcrumbActionGroup, BreadcrumbActions, AutoBreadcrumbs } from '../../Breadcrumbs/Breadcrumbs';
import { SplitLayoutContext } from '../SplitLayoutContext';
import { SplitListView } from '../SplitListView';
import { TableSelectionProvider, TableSelectionFloatingBar } from '../../TableSelection';
import { ActionContextMenu } from '../../ActionContextMenu';
import { SplitFilterBar } from '../components/SplitFilterBar';
import { useSplitLayoutCore } from '../hooks/useSplitLayoutCore';
import type { SplitLayoutProps } from '../types';
import { ExpandToggleButton } from '../ExpandToggleButton';
import { SplitFilterDrawer } from '../components/SplitFilterDrawer';
import { CreateActionButton } from '../../Buttons/CreateActionButton';

/**
 * Layout Especializado: Modo Panel Lateral ('panel').
 * Responsabilidad Única: Renderizar lista compacta en SidePanel + BreadcrumbActions + Vista central.
 */
export function PanelSplitLayout<T extends GridValidRowModel>(props: SplitLayoutProps<T>) {
  const {
    getRowId,
    manager,
    createSlot,
    refreshSlot,
    breadcrumbActionsSlot,
    listWidth = '1/3',
    rowSpacing = 0,
    searchPlaceholder = 'Buscar...',
    listHeaderActions,
    paginationMode = 'minimal',
    getChildren,
    defaultExpanded,
    enableItemNavigation = true,
    selectionActions,
    selectionActionsMenuSide,
    selectionActionsButtonLabel,
    collapseSelectionActionsToCommand,
  } = props;

  const core = useSplitLayoutCore<T>(props);

  const panelBreadcrumbActions = useMemo(() => {
    const hasLegacyCreate = Boolean(
      !core.createActionConfig
      && createSlot
      && manager?.openModal
      && !core.effectiveIsCreating
      && !core.isListActuallyExpanded
    );
    const hasCreate = core.showCreateAction || hasLegacyCreate;
    const hasDetailActions = Boolean(!core.effectiveIsCreating && core.detailActions);
    const hasNavigation = Boolean(enableItemNavigation && core.isNavigatedView);
    const hasViewControls = Boolean(core.showDetail || core.isListActuallyExpanded);
    const hasSelectionActions = Boolean(
      (core.selectionActionsDisplay === 'context-header-menu' || core.selectionActionsDisplay === 'both') &&
      core.selectionActions
    );
    const hasFilterOrSearch = Boolean(core.onSearchChange || core.effectiveSearchSlot || core.effectiveFilterSlot);

    return (
      <BreadcrumbActionGroup>
        {breadcrumbActionsSlot}
        {/* 0. Botón de Buscar y Filtrar en Mobile cuando la lista está expandida a modo tabla */}
        {core.isListActuallyExpanded && hasFilterOrSearch && (
          <TooltipIconButton
            size="xs"
            tooltipText={core.isFilterDrawerOpen ? 'Ocultar filtros y búsqueda' : 'Buscar y filtrar'}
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

        {/* 1. Acciones de Multi-Selección / Menú Contextual */}
        {hasSelectionActions && (
          <ActionContextMenu actions={core.selectionActions} side={selectionActionsMenuSide} showSelectionHeader />
        )}

        {/* 2. Botón Crear / Nuevo Registro (solo si no se está creando) */}
        {core.showCreateAction && core.createActionConfig ? (
          <CreateActionButton
            {...core.createActionConfig}
            onClick={core.handleOpenCreate}
          />
        ) : hasLegacyCreate ? (
          <TooltipIconButton
            size="xs"
            tooltipText="Nuevo registro (N)"
            onClick={() => {
              if (core.isListActuallyExpanded) {
                core.setIsListExpanded(false);
                core.setIsNavigatedView(true);
              }
              manager?.openModal?.();
            }}
          >
            <Plus className="size-4 shrink-0" />
          </TooltipIconButton>
        ) : null}

        {/* 3. Acciones del Ítem Seleccionado (Editar, Eliminar): separador solo si hay botón previo */}
        {hasDetailActions && (
          <div className={cn("flex items-center gap-1", (hasCreate || hasSelectionActions) && "border-l border-soft pl-1 ml-0.5")}>
            {core.detailActions}
          </div>
        )}

        {/* 4. Navegación entre registros en modo foco: separador solo si hay elementos previos */}
        {hasNavigation && (
          <div className={cn("flex items-center gap-0.5", (hasCreate || hasDetailActions || hasSelectionActions) && "border-l border-soft pl-1 ml-0.5")}>
            <TooltipIconButton
              size="xs"
              tooltipText="Registro anterior (Alt+↑)"
              disabled={!core.selection.hasPrevious || core.loading || core.selection.isNavigatingCrossPage}
              onClick={core.selection.handleNavigatePrevious}
            >
              <ChevronUp className="size-4 shrink-0" />
            </TooltipIconButton>
            <TooltipIconButton
              size="xs"
              tooltipText="Registro siguiente (Alt+↓)"
              disabled={!core.selection.hasNext || core.loading || core.selection.isNavigatingCrossPage}
              onClick={core.selection.handleNavigateNext}
            >
              <ChevronDown className="size-4 shrink-0" />
            </TooltipIconButton>
          </div>
        )}

        {/* 5. Acciones extras de grilla y refresco en Mobile cuando está expandido */}
        {core.isListActuallyExpanded && (
          <div className="md:hidden flex items-center gap-1">
            {core.effectiveActionsSlot}
            {refreshSlot}
          </div>
        )}

        {/* 6. Controles de vista: separador solo si hay elementos previos */}
        {hasViewControls && (
          <div className={cn("flex items-center gap-0.5", (hasCreate || hasDetailActions || hasNavigation || hasSelectionActions) && "border-l border-soft pl-1 ml-0.5")}>
            <TooltipIconButton
              size="xs"
              tooltipText={core.isListActuallyExpanded ? 'Ir al panel lateral (Esc)' : 'Cerrar detalle (Esc)'}
              onClick={core.isListActuallyExpanded ? () => core.setIsListExpanded(false) : core.handleCloseDetail}
            >
              {core.isListActuallyExpanded ? (
                <Minimize2 className="size-4 shrink-0" />
              ) : (
                <X className="size-4 shrink-0" />
              )}
            </TooltipIconButton>
          </div>
        )}
      </BreadcrumbActionGroup>
    );
  }, [
    breadcrumbActionsSlot,
    createSlot,
    manager?.openModal,
    core.showCreateAction,
    core.createActionConfig,
    core.handleOpenCreate,
    core.showDetail,
    core.isListActuallyExpanded,
    core.effectiveIsCreating,
    core.detailActions,
    core.isNavigatedView,
    core.selection.hasPrevious,
    core.selection.hasNext,
    core.selection.isNavigatingCrossPage,
    core.selection.handleNavigatePrevious,
    core.selection.handleNavigateNext,
    core.handleCloseDetail,
    core.setIsNavigatedView,
    core.setIsListExpanded,
    core.loading,
    enableItemNavigation,
    core.selectionActionsDisplay,
    core.selectionActions,
    selectionActionsMenuSide,
    core.onSearchChange,
    core.effectiveSearchSlot,
    core.effectiveFilterSlot,
    core.isFilterDrawerOpen,
    core.toggleFilterDrawer,
    core.isFilterActive,
    core.effectiveActionsSlot,
    refreshSlot,
  ]);

  // Atajos de teclado en Modo Panel:
  // - 'f' / 'F': Alternar pantalla completa del detalle
  // - 'Escape': Volver de pantalla completa / restaurar panel lateral / cerrar detalle
  // - 'n' / 'N': Crear nuevo registro (solo si createSlot está disponible)
  useKeyboardShortcuts(
    useMemo(
      () => ({
        f: () => {
          if (core.showDetail || core.effectiveIsCreating) {
            if (core.isNavigatedView) {
              void core.handleBackFromNavigatedView();
            } else {
              core.setIsNavigatedView(true);
            }
          }
        },
        F: () => {
          if (core.showDetail || core.effectiveIsCreating) {
            if (core.isNavigatedView) {
              void core.handleBackFromNavigatedView();
            } else {
              core.setIsNavigatedView(true);
            }
          }
        },
        Escape: () => {
          if (core.isNavigatedView) {
            void core.handleBackFromNavigatedView();
          } else if (core.isListActuallyExpanded) {
            core.setIsListExpanded(false);
          } else if (core.showDetail) {
            void core.handleCloseDetail();
          }
        },
        n: () => {
          if (createSlot && manager?.openModal && !core.effectiveIsCreating) {
            if (core.isListActuallyExpanded) {
              core.setIsListExpanded(false);
              core.setIsNavigatedView(true);
            }
            void manager.openModal();
          }
        },
        N: () => {
          if (createSlot && manager?.openModal && !core.effectiveIsCreating) {
            if (core.isListActuallyExpanded) {
              core.setIsListExpanded(false);
              core.setIsNavigatedView(true);
            }
            void manager.openModal();
          }
        },
      }),
      [core, createSlot, manager]
    ),
    {
      enabled: Boolean(core.showDetail || core.effectiveIsCreating || core.isListActuallyExpanded || createSlot),
      ignoreWhenDialogOpen: false,
    }
  );

  const handleListRowClickInExpandedMode = useCallback((item: T | null) => {
    core.setIsListExpanded(false);
    core.setIsNavigatedView(true);
    core.effectiveOnSelect(item);
  }, [core]);


  const isSidePanelHidden = core.isListActuallyExpanded || core.isNavigatedView;

  return (
    <TableSelectionProvider
      enabled={core.isMultiSelectionActive}
      items={core.rows}
      getItemId={getRowId}
      getChildren={getChildren}
      selectedIds={core.effectiveBatchIds}
      defaultSelectedIds={[]}
      onSelectedIdsChange={core.handleSelectedBatchIdsChange}
      selectionBehavior={core.selectionBehavior}
      isRowSelectable={core.isRowSelectable}
      getRowSelectableReason={core.getRowSelectableReason}
    >
      <SplitLayoutContext.Provider value={core.contextValue}>
        {!isSidePanelHidden && (
          <SidePanel
            position="left"
            widthClass={cn(
              'w-full lg:w-[340px] xl:w-[380px]',
              core.showDetail && 'hidden lg:flex'
            )}
          >
            <TableSelectionProvider
              enabled={core.isMultiSelectionActive}
              items={core.rows}
              getItemId={getRowId}
              getChildren={getChildren}
              selectedIds={core.effectiveBatchIds}
              defaultSelectedIds={[]}
              onSelectedIdsChange={core.handleSelectedBatchIdsChange}
              selectionBehavior={core.selectionBehavior}
              isRowSelectable={core.isRowSelectable}
              getRowSelectableReason={core.getRowSelectableReason}
            >
              <div className="flex flex-col h-full w-full overflow-hidden">
                <SidePanel.Header
                  title={
                    <div className="flex items-center gap-1 min-w-0 overflow-hidden">
                      {/* En desktop (>= lg): solo el título compacto del panel lateral */}
                      <span className="hidden lg:inline text-sm font-semibold text-subtitle-color truncate">
                        {core.effectiveTitle}
                      </span>
                      {/* En mobile/tablet (< lg): el breadcrumb completo + título del panel */}
                      <div className="inline-flex lg:hidden items-center gap-1 min-w-0 overflow-hidden">
                        <AutoBreadcrumbs />
                        {core.effectiveTitle && (
                          <>
                            <span className="text-zinc-300 select-none shrink-0 text-sm">/</span>
                            <span className="text-sm font-bold text-zinc-900 truncate shrink min-w-0">
                              {core.effectiveTitle}
                            </span>
                          </>
                        )}
                      </div>
                      {(core.selectionActionsDisplay === 'context-header-menu' ||
                        core.selectionActionsDisplay === 'both') && (
                          <ActionContextMenu actions={core.selectionActions} side={selectionActionsMenuSide} showSelectionHeader />
                        )}
                    </div>
                  }
                  actions={
                    <div className="flex items-center gap-1 shrink-0">
                      {(core.onSearchChange || core.effectiveSearchSlot || core.effectiveFilterSlot) && (
                        <TooltipIconButton
                          size="xs"
                          tooltipText={core.isFilterDrawerOpen ? 'Ocultar filtros y búsqueda' : 'Buscar y filtrar'}
                          onClick={core.toggleFilterDrawer}
                          className={cn(
                            'relative transition-all duration-150',
                            core.isFilterDrawerOpen &&
                            'bg-transparent text-primary-color font-medium'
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

                      <ExpandToggleButton
                        size="xs"
                        expanded={false}
                        onToggle={() => core.setIsListExpanded(true)}
                        expandTooltip="Expandir listado a pantalla completa"
                        collapseTooltip="Restaurar listado lateral"
                      />

                      {core.effectiveActionsSlot}
                      {refreshSlot}
                    </div>
                  }
                />

                <SplitFilterDrawer
                  isOpen={core.isFilterDrawerOpen}
                  search={core.search}
                  onSearchChange={core.onSearchChange}
                  searchPlaceholder={searchPlaceholder}
                  searchSlot={core.effectiveSearchSlot}
                  filterSlot={core.effectiveFilterSlot}
                />

                <div className="px-2 py-2 overflow-hidden flex flex-col flex-1 min-h-0">
                  <SplitListView<T>
                    rowHeight={props.rowHeight}
                    rowDividers={props.panelRowDividers}
                    rows={core.rows}
                    columns={core.effectiveColumns}
                    getRowId={getRowId}
                    total={core.total}

                    hiddenCount={core.hiddenCount}
                    onClearFilters={core.onClearFilters}
                    hasActiveFilters={core.hasActiveFilters}
                    entitySingular={core.entitySingular}
                    entityPlural={core.entityPlural}
                    page={core.page}
                    pageSize={core.pageSize}
                    onPageChange={core.onPageChange}
                    selected={core.effectiveSelected}
                    onSelect={core.effectiveOnSelect}
                    showDetail={core.showDetail}
                    isInlineSplit={false}
                    listWidth={listWidth}
                    showListHeader={false}
                    headerLabel={core.effectiveTitle}
                    search={core.search}
                    onSearchChange={core.onSearchChange}
                    searchPlaceholder={searchPlaceholder}
                    refreshSlot={null}
                    listHeaderActions={listHeaderActions}
                    rowSpacing={rowSpacing}
                    showColumnHeaders={false}
                    loading={core.loading}
                    loadingVariant={core.loadingVariant}
                    scrollMask={core.scrollMask}
                    layoutMode="panel"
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
                </div>
              </div>
            </TableSelectionProvider>
          </SidePanel>
        )}

        <BreadcrumbActions
          title={core.breadcrumbTitle}
          onBack={
            core.isListActuallyExpanded
              ? () => core.setIsListExpanded(false)
              : core.isNavigatedView
                ? core.handleBackFromNavigatedView
                : core.showDetail
                  ? () => core.effectiveOnSelect(null)
                  : undefined
          }
        >
          {panelBreadcrumbActions}
        </BreadcrumbActions>

        {core.isListActuallyExpanded ? (
          <>
            {props.pageHeader && (
              <div className="shrink-0">
                {props.pageHeader}
              </div>
            )}

            {/* Cajón Desplegable para Mobile (< md) en modo lista expandida */}
            <SplitFilterDrawer
              isOpen={core.isFilterDrawerOpen}
              search={core.search}
              onSearchChange={core.onSearchChange}
              searchPlaceholder={searchPlaceholder}
              searchSlot={core.effectiveSearchSlot}
              filterSlot={core.effectiveFilterSlot}
              className="md:hidden"
            />

            <SplitFilterBar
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

            <div className="flex-1 min-h-0 border border-transparent overflow-hidden flex flex-col">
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
                onSelect={handleListRowClickInExpandedMode}
                showDetail={false}
                isInlineSplit={false}
                listWidth={listWidth}
                showListHeader={false}
                refreshSlot={null}
                showColumnHeaders={true}
                loading={core.loading}
                loadingVariant={core.loadingVariant}
                layoutMode="split"
                paginationMode="normal"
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
            </div>
          </>
        ) : (
          <div className="flex-1 min-h-0 flex flex-col overflow-hidden w-full max-w-full relative">
            <div className="w-full max-w-full flex-1 flex flex-col min-h-0 overflow-y-auto overflow-x-hidden">
              {(core.effectiveIsCreating && createSlot) || (core.effectiveSelected && core.effectiveEditSlot) ? (
                <div
                  className={cn(
                    'w-full max-w-full flex-1 flex flex-col min-h-0',
                    core.isNavigatedView && cn('mt-0 mx-auto', core.maxWidthConfig.className)
                  )}
                  style={core.isNavigatedView ? core.maxWidthConfig.style : undefined}
                >
                  {core.effectiveIsCreating && createSlot
                    ? typeof createSlot === 'function' ? createSlot() : createSlot
                    : typeof core.effectiveEditSlot === 'function'
                      ? core.effectiveEditSlot(core.effectiveSelected!, manager?.isEditing ?? false)
                      : core.effectiveEditSlot}
                </div>
              ) : (
                <div className="hidden lg:flex w-full flex-1 flex-col items-center justify-center p-8 text-center min-h-[400px]">
                  <div className="w-12 h-12 rounded-2xl bg-zinc-100  flex items-center justify-center text-secondary-color mb-3">
                    <FileText className="w-6 h-6 stroke-1" />
                  </div>
                  <h3 className="text-sm font-semibold text-primary-color mb-1">
                    Ningún registro seleccionado
                  </h3>
                  <p className="text-xs text-secondary-color max-w-sm">
                    Selecciona un elemento de la lista en el panel lateral para ver y editar su detalle completo.
                  </p>
                </div>
              )}
            </div>
          </div>
        )}

        {(core.selectionActionsDisplay === 'floating' ||
          core.selectionActionsDisplay === 'both') &&
          core.isMultiSelectionActive &&
          !core.isNavigatedView && (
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
