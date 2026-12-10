import type { GridValidRowModel } from '@mui/x-data-grid';
import { ArrowLeft, ChevronDown, ChevronUp, X } from 'lucide-react';
import { useMemo, type ReactNode } from 'react';
import { BreadcrumbActions } from '../Breadcrumbs/Breadcrumbs';
import { SplitHeaderButton } from './SplitHeaderButton';
import { SplitInlineDetailView } from './SplitInlineDetailView';
import type { ItemNavigationRenderProps, SplitExpandedMaxWidth, SplitModalHeight, SplitModalMinHeight, SplitModalWidth, SplitDrawerWidth, SplitLayoutMode } from './types';

export interface SplitDetailContainerProps<T extends GridValidRowModel> {
  selected: T | null;
  isCreating: boolean;
  isEditing: boolean;
  editSlot?: ReactNode | ((item: T, isEditing: boolean) => ReactNode);
  createSlot?: ReactNode | (() => ReactNode);
  panelTitle: ReactNode;
  breadcrumbTitle?: string;
  isNavigatedView: boolean;
  isMaximized: boolean;
  expandedMaxWidth?: SplitExpandedMaxWidth;
  modalHeight?: SplitModalHeight;
  modalMinHeight?: SplitModalMinHeight;
  modalWidth?: SplitModalWidth;
  showExpandButton?: boolean;
  drawerWidth?: SplitDrawerWidth;
  drawerStorageKey?: string;
  entitySingular?: string;
  detailActions: ReactNode;
  layoutMode: SplitLayoutMode;
  showNavigationInDetailHeader?: boolean;
  enableItemNavigation?: boolean;
  renderItemNavigation?: (props: ItemNavigationRenderProps<T>) => ReactNode;
  globalTotal: number;
  hasPrevious: boolean;
  hasNext: boolean;
  handleNavigatePrevious: () => Promise<void>;
  handleNavigateNext: () => Promise<void>;
  currentIndex: number;
  globalIndex: number;
  page: number;
  pageSize: number;
  flattenedRowsLength: number;
  loading: boolean;
  isNavigatingCrossPage: boolean;
  onExpandNavigate?: (selectedItem: T) => void;
  setIsNavigatedView: (value: boolean) => void;
  setIsMaximized: (value: boolean | ((prev: boolean) => boolean)) => void;
  onCloseDetail: () => void | Promise<void>;
  onBackFromNavigatedView: () => void | Promise<void>;
  hasTabs?: boolean;
  detailHeaderBorder?: boolean;
  detailHeaderNoBottomPadding?: boolean;
  detailHeaderClassName?: string;
  detailHeaderHeight?: number | string;
}

export function SplitDetailSlot<T extends GridValidRowModel>({
  selected,
  isEditing,
  isCreating,
  editSlot,
  createSlot,
}: {
  selected: T | null;
  isEditing: boolean;
  isCreating: boolean;
  editSlot?: ReactNode | ((item: T, isEditing: boolean) => ReactNode);
  createSlot?: ReactNode | (() => ReactNode);
}) {
  if (isCreating) {
    if (typeof createSlot === 'function') return <>{createSlot()}</>;
    return <>{createSlot}</>;
  }

  if (selected) {
    if (typeof editSlot === 'function') return <>{editSlot(selected, isEditing)}</>;
    return <>{editSlot}</>;
  }

  return null;
}

export function SplitDetailContainer<T extends GridValidRowModel>({
  selected,
  isCreating,
  isEditing,
  editSlot,
  createSlot,
  panelTitle,
  breadcrumbTitle,
  isNavigatedView,
  isMaximized,
  expandedMaxWidth,
  modalHeight,
  modalMinHeight,
  modalWidth,
  showExpandButton = true,
  drawerWidth,
  drawerStorageKey,
  entitySingular,
  detailActions,
  layoutMode,
  showNavigationInDetailHeader = false,
  enableItemNavigation = true,
  renderItemNavigation,
  globalTotal,
  hasPrevious,
  hasNext,
  handleNavigatePrevious,
  handleNavigateNext,
  currentIndex,
  globalIndex,
  page,
  pageSize,
  flattenedRowsLength,
  loading,
  isNavigatingCrossPage,
  onExpandNavigate,
  setIsNavigatedView,
  setIsMaximized,
  onCloseDetail,
  onBackFromNavigatedView,
  hasTabs,
  detailHeaderBorder,
  detailHeaderNoBottomPadding,
  detailHeaderClassName,
  detailHeaderHeight,
}: SplitDetailContainerProps<T>) {
  const hasHeaderActions = Boolean(detailActions);
  const headerActions = hasHeaderActions ? detailActions : null;

  const navigationControls = useMemo(() => {
    if (!enableItemNavigation || !selected || isCreating || globalTotal <= 1) {
      return null;
    }

    if (renderItemNavigation) {
      return renderItemNavigation({
        hasPrevious,
        hasNext,
        onPrevious: handleNavigatePrevious,
        onNext: handleNavigateNext,
        currentIndex,
        globalIndex,
        total: globalTotal,
        page,
        pageSize,
        currentItem: selected,
      });
    }

    const prevTitle = hasPrevious
      ? currentIndex === 0
        ? `Registro anterior (Pág. ${page - 1})`
        : globalIndex > 0
          ? `Registro anterior (${globalIndex - 1} de ${globalTotal})`
          : 'Registro anterior'
      : 'Primer registro alcanzado';

    const nextTitle = hasNext
      ? currentIndex === flattenedRowsLength - 1
        ? `Registro siguiente (Pág. ${page + 1})`
        : globalIndex > 0
          ? `Registro siguiente (${globalIndex + 1} de ${globalTotal})`
          : 'Registro siguiente'
      : 'Último registro alcanzado';

    return (
      <div className="flex items-center gap-0.5">
        <SplitHeaderButton
          onClick={handleNavigatePrevious}
          disabled={!hasPrevious || loading || isNavigatingCrossPage}
          title={loading ? 'Cargando registros...' : prevTitle}
          aria-label="Registro anterior"
        >
          <ChevronUp size={16} />
        </SplitHeaderButton>
        <SplitHeaderButton
          onClick={handleNavigateNext}
          disabled={!hasNext || loading || isNavigatingCrossPage}
          title={loading ? 'Cargando registros...' : nextTitle}
          aria-label="Registro siguiente"
        >
          <ChevronDown size={16} />
        </SplitHeaderButton>
      </div>
    );
  }, [
    enableItemNavigation,
    selected,
    isCreating,
    globalTotal,
    renderItemNavigation,
    hasPrevious,
    hasNext,
    handleNavigatePrevious,
    handleNavigateNext,
    currentIndex,
    globalIndex,
    page,
    pageSize,
    flattenedRowsLength,
    loading,
    isNavigatingCrossPage,
  ]);

  return (
    <>
      {isNavigatedView && (selected || isCreating) && (
        <BreadcrumbActions
          title={breadcrumbTitle}
          onBack={onBackFromNavigatedView}
        >
          <div className="flex items-center gap-1.5 shrink-0">
            {headerActions}
            {hasHeaderActions && <div className="w-[1px] h-4 bg-slate-200 mx-0.5" />}
            {navigationControls}
            {navigationControls && <div className="w-[1px] h-4 bg-slate-200 mx-0.5" />}
            {layoutMode !== 'fullscreen' && (


              <SplitHeaderButton
                onClick={onBackFromNavigatedView}
                title="Volver atrás"
              >
                <ArrowLeft size={16} />
              </SplitHeaderButton>
            )}
            <SplitHeaderButton onClick={onCloseDetail} title="Cerrar detalle">
              <X size={16} />
            </SplitHeaderButton>
          </div>
        </BreadcrumbActions>
      )}

      <SplitInlineDetailView<T>
        isDrawerStyle={layoutMode === 'drawer' && !isNavigatedView}
        isModalStyle={layoutMode === 'modal' && !isNavigatedView}
        isNavigatedView={isNavigatedView}
        isMaximized={isMaximized}
        title={panelTitle}
        expandedMaxWidth={expandedMaxWidth}
        modalHeight={modalHeight}
        modalMinHeight={modalMinHeight}
        modalWidth={modalWidth}
        showExpandButton={showExpandButton}
        drawerWidth={drawerWidth}
        drawerStorageKey={drawerStorageKey}
        entitySingular={entitySingular}
        detailActions={headerActions}
        navigationSlot={showNavigationInDetailHeader ? navigationControls : undefined}
        layoutMode={layoutMode}
        selected={selected}
        onExpandNavigate={onExpandNavigate}
        setIsNavigatedView={setIsNavigatedView}
        setIsMaximized={setIsMaximized}
        onClose={onCloseDetail}
        onBack={onBackFromNavigatedView}
        hasTabs={hasTabs}
        detailHeaderBorder={detailHeaderBorder}
        detailHeaderNoBottomPadding={detailHeaderNoBottomPadding}
        detailHeaderClassName={detailHeaderClassName}
        detailHeaderHeight={detailHeaderHeight}
        detailSlot={
          <SplitDetailSlot<T>
            selected={selected}
            isEditing={isEditing}
            isCreating={isCreating}
            editSlot={editSlot}
            createSlot={createSlot}
          />
        }
      />
    </>
  );
}
