import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useMediaQuery } from '@/shared/hooks/useMediaQuery';
import { createSelectionColumn } from '../../TableSelection';
import { SPLIT_LAYOUT_COMPACT_MEDIA_QUERY } from '../constants';
import type { SplitLayoutContextType } from '../SplitLayoutContext';
import {
  getHierarchyPath,
  getItemTitle,
  resolveExpandedMaxWidth,
  type SplitLayoutProps,
} from '../types';
import { useSplitLayoutSelection } from '../useSplitLayoutSelection';
import { DEFAULT_TABLE_LOADING_VARIANT } from '../../tableLoading.config';
import {
  ENTITY_CREATE_QUERY_PARAM,
  ENTITY_CREATE_QUERY_VALUE,
} from '@/shared/navigation/entityListNavigation';

/**
 * Hook centralizado que encapsula toda la lógica de estado, navegación,
 * resolución de managers y selección para todos los modos de SplitLayout (DRY & SRP).
 */
export function useSplitLayoutCore<T extends GridValidRowModel>({
  // ── Fuente de datos ────────────────────────────────────────────────────────
  // `query` es la fuente autoritativa. Las flat props son el fallback declarativo
  // para usos sin hook de dominio. Una sola ?? por campo en el cuerpo.
  query,
  rows: rowsProp = [],
  total: totalProp,
  totalCount: totalCountProp,
  page: pageProp = 1,
  pageSize: pageSizeProp = 10,
  loading: loadingProp = false,
  loadingVariant: loadingVariantProp = DEFAULT_TABLE_LOADING_VARIANT,
  scrollMask = false,
  search: searchProp,
  onSearchChange: onSearchChangeProp,
  onPageChange: onPageChangeProp,
  onClearFilters: onClearFiltersProp,
  hasActiveFilters: hasActiveFiltersProp,
  // ── Grid ───────────────────────────────────────────────────────────────────
  columns,
  compactColumns,
  expandedColumns,
  getRowId,
  // ── Manager y selección ────────────────────────────────────────────────────
  manager,
  selected,
  onSelect,
  onRowClick,
  // ── Slots ──────────────────────────────────────────────────────────────────
  editSlot,
  detailSlot,
  createSlot,
  createAction,
  // ── Estado de creación ─────────────────────────────────────────────────────
  isCreating,
  onCloseCreate,
  // ── Títulos ────────────────────────────────────────────────────────────────
  title = '',
  headerLabel = '',
  editTitle,
  detailTitle,
  createTitle,
  // ── Jerarquía y navegación ─────────────────────────────────────────────────
  getChildren,
  rowGrouping,
  getItemTitle: customGetItemTitle,
  showPagination = true,
  expandedRowIds,
  onExpandedRowIdsChange,
  enableItemNavigation = true,
  showHierarchyBreadcrumbs = true,
  onNavigatePrevious,
  onNavigateNext,
  // ── Multi-selección ────────────────────────────────────────────────────────
  enableMultiSelection,
  showSelectionColumn,
  selectedBatchIds: controlledBatchIds,
  onSelectedBatchIdsChange: onControlledBatchIdsChange,
  isRowSelectable,
  getRowSelectableReason,
  selectionActions,
  selectionActionsDisplay = 'floating',
  selectionBehavior = 'smart-replace',
  // ── Layout ─────────────────────────────────────────────────────────────────
  layoutMode = 'split',
  expandedMaxWidth = 'extra-wide',
  modalHeight = 'standard',
  showColumnHeaders,
  // ── Slots con alias ────────────────────────────────────────────────────────
  searchSlot,
  filterSlot,
  leftSlot,
  actionsSlot,
  rightSlot,
  // ── Etiquetas de entidad ───────────────────────────────────────────────────
  entitySingular = 'tarea',
  entityPlural = 'tareas',
  // ── Configuración de detalle y encabezado ──────────────────────────────────
  hasTabs = false,
  detailHeaderBorder,
  detailHeaderNoBottomPadding,
  detailHeaderClassName,
  detailHeaderHeight,
}: SplitLayoutProps<T>) {

  // ── 1. Datos ───────────────────────────────────────────────────────────────
  // `query` tiene prioridad. Si no hay query, se usan las flat props.
  const rows = query?.items ?? rowsProp;
  const total = query?.total ?? totalProp ?? rows.length;
  const totalCount = query?.totalCount ?? totalCountProp ?? total;
  const page = query?.page ?? pageProp;
  const pageSize = query?.pageSize ?? pageSizeProp;
  const loading = query?.loading ?? loadingProp;
  const loadingVariant = query?.loadingVariant ?? loadingVariantProp;
  const search = query?.search ?? searchProp;
  const onSearchChange = query?.setSearch ?? onSearchChangeProp;
  const onPageChange = query?.setPage ?? onPageChangeProp ?? (() => { });
  const onClearFilters = query?.onClearFilters ?? onClearFiltersProp;
  const hasActiveFilters =
    hasActiveFiltersProp ??
    query?.hasActiveFilters ??
    Boolean(search && search.trim().length > 0);
  const hiddenCount = Math.max(0, totalCount - total);

  // ── 2. Resolución de estado (Manager vs. props controladas) ────────────────
  const itemFromRows = useMemo(() => {
    if (manager?.selectedId === null || manager?.selectedId === undefined) return null;
    return rows.find((r) => String(getRowId(r)) === String(manager.selectedId)) ?? null;
  }, [rows, manager?.selectedId, getRowId]);

  const hasManagedSelection = manager?.selectedId !== null && manager?.selectedId !== undefined;
  const managedSelected = manager?.selectedItem ?? itemFromRows;
  // La navegación puede quitar o reemplazar la selección antes de resolver el
  // descarte. Conservar el editor que el manager todavía tiene abierto mantiene
  // montados su borrador y su guard hasta que el cambio sea autorizado.
  const selectedReference = hasManagedSelection
    ? selected && String(getRowId(selected)) === String(manager.selectedId) ? selected : managedSelected
    : selected !== undefined ? selected : managedSelected;
  const effectiveSelected = selectedReference
    ?? (hasManagedSelection ? ({ id: manager.selectedId } as unknown as T) : null);

  const effectiveIsCreating = isCreating !== undefined ? isCreating : (manager?.isCreating ?? false);
  const effectiveOnCloseCreate = onCloseCreate ?? (() => manager?.closeModal(true));

  // ── 3. Slots y títulos ─────────────────────────────────────────────────────
  const effectiveTitle = title || headerLabel;
  const effectiveSearchSlot = searchSlot;
  const effectiveFilterSlot = filterSlot ?? leftSlot;
  const effectiveActionsSlot = actionsSlot ?? rightSlot;
  const effectiveEditSlot = editSlot ?? detailSlot;
  // createTitle y editTitle son ReactNode; los leemos sólo como string cuando lo necesitamos
  const effectiveEditTitle = editTitle ?? detailTitle;

  // ── 4. Estado local de UI ──────────────────────────────────────────────────
  const [panelOpen, setPanelOpen] = useState(false);
  const [isMaximized, setIsMaximized] = useState(false);
  const [detailActions, setDetailActions] = useState<ReactNode>(null);
  const [resolvedDetailTitle, setDetailTitle] = useState<{ id: string; title: string } | null>(null);
  const [isNavigatedView, setIsNavigatedView] = useState(false);
  const [isListExpanded, setIsListExpanded] = useState(layoutMode === 'table-panel');
  const [isFilterDrawerOpen, setIsFilterDrawerOpen] = useState(false);
  const isCompactViewport = useMediaQuery(SPLIT_LAYOUT_COMPACT_MEDIA_QUERY);
  const ownsCompactNavigationRef = useRef(false);
  const suppressCompactNavigationRef = useRef(false);

  const toggleFilterDrawer = useCallback(() => {
    setIsFilterDrawerOpen((prev) => !prev);
  }, []);

  const isFilterActive = Boolean((search && search.trim().length > 0) || hasActiveFilters);

  const beforeCloseRef = useRef<(() => Promise<boolean>) | null>(null);
  const checkBeforeClose = useCallback(async () => beforeCloseRef.current?.() ?? true, []);

  useEffect(() => {
    if (manager?.registerBeforeClose) {
      // El formulario puede cambiar su guard sin volver a renderizar el layout.
      // El manager consulta siempre la función vigente, incluso en un alta.
      manager.registerBeforeClose(checkBeforeClose);
      return () => manager.registerBeforeClose?.(null);
    }
  }, [manager?.registerBeforeClose, checkBeforeClose]);

  // ── 5. Callbacks de selección y cierre ────────────────────────────────────
  const effectiveOnSelect = useCallback(
    (item: T | null, options?: { forceOpen?: boolean; source?: 'click' | 'keyboard' | 'nav' }) => {
      if (item) {
        suppressCompactNavigationRef.current = false;
        const isDrawerOrModal = layoutMode === 'modal' || layoutMode === 'drawer';
        const shouldOpen = options?.forceOpen ?? (!isDrawerOrModal || panelOpen || options?.source === 'click');

        if (shouldOpen) {
          setPanelOpen(true);
          if (isCompactViewport && layoutMode !== 'drawer') {
            ownsCompactNavigationRef.current = true;
            setIsNavigatedView(true);
          }
          if (layoutMode === 'table-panel') {
            setIsListExpanded(false);
          }
          if (manager?.openView) {
            void manager.openView(item);
          } else if (manager?.setSelectedItem) {
            manager.setSelectedItem(item);
          }
        } else {
          manager?.setSelectedItem?.(item);
        }
        onSelect?.(item);
      } else {
        ownsCompactNavigationRef.current = false;
        suppressCompactNavigationRef.current = false;
        setPanelOpen(false);
        setIsNavigatedView(false);
        if (layoutMode === 'table-panel') {
          setIsListExpanded(true);
        }
        if (manager?.closeModal) void manager.closeModal(true);
        onSelect?.(null);
      }
    },
    [onSelect, manager, layoutMode, panelOpen, isCompactViewport]
  );

  const handleCloseDetail = useCallback(async () => {
    if (beforeCloseRef.current) {
      const canClose = await beforeCloseRef.current();
      if (!canClose) return;
    }
    if (effectiveIsCreating) {
      effectiveOnCloseCreate();
    } else {
      effectiveOnSelect(null);
    }
    ownsCompactNavigationRef.current = false;
    suppressCompactNavigationRef.current = false;
    setIsNavigatedView(false);
    setPanelOpen(false);
    if (layoutMode === 'table-panel') {
      setIsListExpanded(true);
    }
  }, [effectiveIsCreating, effectiveOnCloseCreate, effectiveOnSelect, layoutMode]);

  // ── 6. Visibilidad del panel de detalle ────────────────────────────────────
  const showDetail =
    layoutMode === 'modal' || layoutMode === 'drawer'
      ? Boolean(manager ? manager.isOpen : (panelOpen && (effectiveSelected || effectiveIsCreating)))
      : Boolean(effectiveSelected || effectiveIsCreating);

  const isListActuallyExpanded = isListExpanded && !effectiveIsCreating;

  const createActionConfig = createAction
    ? {
      ...createAction,
      disabled: createAction.disabled || effectiveIsCreating || Boolean(manager?.isEditing),
    }
    : undefined;
  const showCreateAction = Boolean(createActionConfig && createSlot && manager?.openModal);

  const handleOpenCreate = useCallback(() => {
    if (!createSlot || !manager?.openModal || createActionConfig?.disabled) return;
    suppressCompactNavigationRef.current = false;
    if (isListActuallyExpanded) {
      setIsListExpanded(false);
    }
    void manager.openModal();
  }, [createActionConfig?.disabled, createSlot, isListActuallyExpanded, manager]);

  const pendingAutoCreateRef = useRef(
    typeof window !== 'undefined'
      && new URLSearchParams(window.location.search).get(ENTITY_CREATE_QUERY_PARAM) === ENTITY_CREATE_QUERY_VALUE,
  );

  useEffect(() => {
    if (!pendingAutoCreateRef.current) return;
    if (!showCreateAction || createActionConfig?.disabled || effectiveIsCreating || effectiveSelected) return;
    pendingAutoCreateRef.current = false;
    const stripCreateParam = () => {
      if (typeof window === 'undefined') return;
      const url = new URL(window.location.href);
      if (!url.searchParams.has(ENTITY_CREATE_QUERY_PARAM)) return;
      url.searchParams.delete(ENTITY_CREATE_QUERY_PARAM);
      window.history.replaceState(window.history.state, '', `${url.pathname}${url.search}${url.hash}`);
    };
    stripCreateParam();
    handleOpenCreate();
    queueMicrotask(stripCreateParam);
  }, [
    createActionConfig?.disabled,
    effectiveIsCreating,
    effectiveSelected,
    handleOpenCreate,
    showCreateAction,
  ]);

  // En mobile/tablet, los modos que reemplazan la lista usan navegación
  // lista -> detalle. El drawer conserva siempre su superficie modal montada:
  // hacerlo navegable lo convertiría indebidamente en un fullscreen.
  // El estado vuelve a desktop sólo si esta regla automática fue quien lo activó;
  // un fullscreen solicitado expresamente por el usuario se conserva.
  useEffect(() => {
    const hasVisibleContent = Boolean(effectiveSelected || effectiveIsCreating);
    const shouldNavigate = layoutMode !== 'drawer'
      && isCompactViewport
      && hasVisibleContent
      && !isListActuallyExpanded;

    if (shouldNavigate && !isNavigatedView && !suppressCompactNavigationRef.current) {
      ownsCompactNavigationRef.current = true;
      setIsNavigatedView(true);
      return;
    }

    // `manager.openView/openEdit` puede resolver en una microtarea. Mientras
    // `panelOpen` sea true, la ausencia transitoria de selected no significa
    // que se haya abandonado la navegación móvil iniciada desde el listado.
    if (
      (!isCompactViewport || (!hasVisibleContent && !panelOpen))
      && ownsCompactNavigationRef.current
    ) {
      ownsCompactNavigationRef.current = false;
      suppressCompactNavigationRef.current = false;
      setIsNavigatedView(false);
    }
  }, [
    effectiveIsCreating,
    effectiveSelected,
    isCompactViewport,
    isListActuallyExpanded,
    isNavigatedView,
    layoutMode,
    panelOpen,
  ]);

  useEffect(() => {
    if (effectiveIsCreating && isListExpanded) {
      setIsListExpanded(false);
    }
  }, [effectiveIsCreating, isListExpanded]);

  // Si no hay ítem seleccionado ni se está creando, salir automáticamente del modo pantalla completa/foco
  useEffect(() => {
    if (!effectiveSelected && !effectiveIsCreating) {
      setIsNavigatedView(false);
      setIsMaximized(false);
    }
  }, [effectiveSelected, effectiveIsCreating, isNavigatedView, isMaximized]);

  // ── 7. Selección y navegación ──────────────────────────────────────────────
  const selection = useSplitLayoutSelection<T>({
    rows,
    total,
    page,
    pageSize,
    onPageChange,
    getRowId,
    getChildren,
    selectedItem: effectiveSelected,
    isNavigatedView,
    isExpanded: isMaximized,
    effectiveMode: layoutMode,
    panelOpen,
    isCreating: effectiveIsCreating,
    enableItemNavigation,
    loading,
    manager,
    onSelect,
    effectiveOnSelect,
    onNavigateNext,
    onNavigatePrevious,
    beforeCloseRef,
    setPanelOpen,
    setIsNavigatedView,
    expandedRowIds,
    onExpandedRowIdsChange,
  });

  // ── 8. Breadcrumbs ─────────────────────────────────────────────────────────
  const ancestorPath = useMemo(() => {
    if (!selectedReference || rows.length === 0) return [];
    return getHierarchyPath(rows, selectedReference, getRowId, getChildren);
  }, [rows, selectedReference, getRowId, getChildren]);

  const authoritativeTitle = resolvedDetailTitle && effectiveSelected
    && String(getRowId(effectiveSelected)) === String(resolvedDetailTitle.id) ? resolvedDetailTitle.title : undefined;
  const breadcrumbTitle = useMemo(() => {
    if (isListActuallyExpanded) {
      return effectiveTitle || undefined;
    }
    if (effectiveIsCreating) {
      if (createTitle !== undefined && createTitle !== null) {
        return typeof createTitle === 'string' ? createTitle : undefined;
      }
      return 'Crear';
    }
    if (!effectiveSelected) return undefined;
    if (authoritativeTitle) return authoritativeTitle;
    if (effectiveEditTitle !== undefined && effectiveEditTitle !== null) {
      return typeof effectiveEditTitle === 'string' ? effectiveEditTitle : undefined;
    }
    if (!selectedReference) return 'Detalle';
    const resolveTitle = (item: any) => (customGetItemTitle ? customGetItemTitle(item) : getItemTitle(item));
    if (showHierarchyBreadcrumbs && getChildren && ancestorPath.length > 1) {
      return ancestorPath.map((item) => resolveTitle(item)).filter(Boolean).join(' / ');
    }
    const itemTitle = resolveTitle(selectedReference);
    if (itemTitle) return itemTitle;
    return undefined;
  }, [isListActuallyExpanded, effectiveTitle, effectiveIsCreating, createTitle, effectiveSelected, selectedReference, showHierarchyBreadcrumbs, getChildren, ancestorPath, effectiveEditTitle, customGetItemTitle, authoritativeTitle]);

  const handleBackFromNavigatedView = useCallback(() => {
    // En el modo fullscreen el detalle reemplaza al listado por definición.
    // Volver debe abandonar la selección; apagar sólo la bandera visual deja
    // el detalle montado porque el ítem continúa seleccionado.
    if (layoutMode === 'fullscreen') {
      void handleCloseDetail();
      return;
    }

    // En navegación compacta el detalle fullscreen reemplaza a la lista: volver
    // debe cerrar el detalle y restaurar la lista en una única transición.
    // Si el fullscreen fue solicitado explícitamente, vuelve a su presentación
    // anterior (modal, drawer o panel) sin cerrar el formulario.
    if (isCompactViewport && ownsCompactNavigationRef.current) {
      void handleCloseDetail();
      return;
    }

    ownsCompactNavigationRef.current = false;
    suppressCompactNavigationRef.current = isCompactViewport;
    setIsMaximized(false);
    setIsNavigatedView(false);
  }, [handleCloseDetail, isCompactViewport, layoutMode]);

  // ── 9. Multi-selección ─────────────────────────────────────────────────────
  const [internalBatchIds, setInternalBatchIds] = useState<(string | number)[]>([]);
  const effectiveBatchIds = controlledBatchIds !== undefined ? controlledBatchIds : internalBatchIds;
  const handleSelectedBatchIdsChange = useCallback(
    (ids: (string | number)[]) => {
      if (onControlledBatchIdsChange) {
        onControlledBatchIdsChange(ids);
      } else {
        setInternalBatchIds(ids);
      }
    },
    [onControlledBatchIdsChange]
  );
  // El motor funcional de selección se activa con enableMultiSelection
  const isMultiSelectionActive = Boolean(enableMultiSelection ?? onControlledBatchIdsChange);
  // La columna física de checkboxes en la UI SOLO se inyecta si showSelectionColumn es true
  const shouldShowSelectionColumn = isMultiSelectionActive && Boolean(showSelectionColumn);

  // ── 10. Columnas efectivas ─────────────────────────────────────────────────
  const effectiveColumns = useMemo(() => {
    let baseCols: GridColDef<T>[] = columns;
    if (isListActuallyExpanded && expandedColumns && expandedColumns.length > 0) {
      baseCols = expandedColumns;
    } else if (!isListActuallyExpanded && compactColumns && compactColumns.length > 0) {
      baseCols = compactColumns;
    }
    if (!shouldShowSelectionColumn) return baseCols;
    const hasSelectionCol = baseCols.some((col) => col.field === '__selection__');
    if (hasSelectionCol) return baseCols;
    return [createSelectionColumn<T>(getRowId, isRowSelectable, getRowSelectableReason), ...baseCols];
  }, [columns, expandedColumns, compactColumns, isListActuallyExpanded, shouldShowSelectionColumn, getRowId, isRowSelectable, getRowSelectableReason]);

  const panelTitle = useMemo(() => {
    if (effectiveIsCreating) {
      if (createTitle !== undefined && createTitle !== null) {
        return createTitle;
      }
      return 'Crear';
    }
    if (authoritativeTitle) return authoritativeTitle;
    if (effectiveEditTitle !== undefined && effectiveEditTitle !== null) {
      return effectiveEditTitle;
    }
    if (selectedReference) {
      const resolveTitle = customGetItemTitle ? customGetItemTitle(selectedReference) : getItemTitle(selectedReference);
      if (resolveTitle && resolveTitle !== '—') return resolveTitle;
    }
    return 'Detalle';
  }, [effectiveIsCreating, createTitle, effectiveEditTitle, selectedReference, customGetItemTitle, authoritativeTitle]);

  // showColumnHeaders: si no se pasa, el modo panel oculta headers por defecto.
  const effectiveShowColumnHeaders = showColumnHeaders ?? layoutMode !== 'panel';

  // ── 11. Context value ──────────────────────────────────────────────────────
  const contextValue = useMemo<SplitLayoutContextType>(
    () => ({
      panelOpen,
      setPanelOpen,
      isMaximized: isNavigatedView || isMaximized,
      setIsMaximized,
      isNavigatedView,
      setIsNavigatedView,
      isExpanded: isNavigatedView || isMaximized,
      isListExpanded,
      setIsListExpanded,
      layoutMode,
      modalHeight,
      onCloseDetail: handleCloseDetail,
      setDetailActions,
      setDetailTitle,
      hasTabs: Boolean(hasTabs),
      detailOpen: showDetail,
      registerBeforeEdit: manager?.registerBeforeEdit,
      registerBeforeClose: (fn) => {
        beforeCloseRef.current = fn;
      },
    }),
    [panelOpen, isNavigatedView, isMaximized, isListExpanded, layoutMode, modalHeight, handleCloseDetail, setDetailActions, hasTabs, showDetail, manager?.registerBeforeEdit]
  );

  const maxWidthConfig = useMemo(() => resolveExpandedMaxWidth(expandedMaxWidth), [expandedMaxWidth]);

  return {
    // Datos
    rows,
    total,
    totalCount,
    page,
    pageSize,
    loading,
    loadingVariant,
    scrollMask,
    search,
    onSearchChange,
    onPageChange,
    onClearFilters,
    hiddenCount,
    hasActiveFilters,
    entitySingular,
    entityPlural,
    // Selección y estado
    effectiveSelected,
    effectiveIsCreating,
    effectiveOnSelect,
    onRowClick,
    handleCloseDetail,
    showDetail,
    panelOpen,
    setPanelOpen,
    isMaximized,
    setIsMaximized,
    isNavigatedView,
    setIsNavigatedView,
    isListExpanded,
    setIsListExpanded,
    isListActuallyExpanded,
    handleBackFromNavigatedView,
    // Slots y títulos
    effectiveTitle,
    effectiveSearchSlot,
    effectiveFilterSlot,
    effectiveActionsSlot,
    effectiveEditSlot,
    effectiveEditTitle,
    createSlot,
    createActionConfig,
    showCreateAction,
    handleOpenCreate,
    detailActions,
    setDetailActions,
    breadcrumbTitle,
    panelTitle,
    isFilterDrawerOpen,
    setIsFilterDrawerOpen,
    toggleFilterDrawer,
    isFilterActive,
    // Columnas y layout
    effectiveColumns,
    effectiveShowColumnHeaders,
    isMultiSelectionActive,
    effectiveBatchIds,
    handleSelectedBatchIdsChange,
    isRowSelectable,
    getRowSelectableReason,
    selectionActions,
    selectionActionsDisplay,
    selectionBehavior,
    effectiveMode: layoutMode,
    contextValue,
    maxWidthConfig,
    beforeCloseRef,
    selection,
    getChildren,
    rowGrouping,
    showPagination,
    expandedRowIds,
    onExpandedRowIdsChange,
    hasTabs: Boolean(hasTabs),
    detailHeaderBorder,
    detailHeaderNoBottomPadding,
    detailHeaderClassName,
    detailHeaderHeight,
  };
}
