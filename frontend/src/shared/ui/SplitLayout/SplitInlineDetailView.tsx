import { cn } from '@/lib/utils';
import { useCallback, useEffect, useMemo, useRef, type ReactNode } from 'react';
import { SplitDetailHeader } from './SplitDetailHeader';
import { useAutoModalHeight } from './hooks/useAutoModalHeight';
import {
  resolveExpandedMaxWidth,
  resolveModalHeight,
  resolveModalMinHeight,
  resolveModalWidth,
  resolveDrawerWidth,
  type SplitExpandedMaxWidth,
  type SplitModalHeight,
  type SplitModalMinHeight,
  type SplitModalWidth,
  type SplitDrawerWidth,
  type SplitLayoutMode,
} from './types';
import { useKeyboardShortcuts } from '@/shared/hooks/useKeyboardShortcuts';
import { DrawerResizeHandle, useDrawerResize } from '@/components/ui/drawer';

const MousePointerClickIcon = ({ className = "w-5 h-5" }: { className?: string }) => (
  <svg
    className={className}
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="1.75"
    strokeLinecap="round"
    strokeLinejoin="round"
  >
    <path d="m9 9 5 12 1.8-5.2L21 14Z" />
    <path d="M7.2 2.2 8 5.1" />
    <path d="m5.1 8-2.9-.8" />
    <path d="M14 4.1 12 6" />
    <path d="m6 12-1.9 2" />
  </svg>
);

export interface SplitInlineDetailViewProps<T> {
  isNavigatedView: boolean;
  isMaximized: boolean;
  title?: ReactNode;
  expandedMaxWidth?: SplitExpandedMaxWidth;
  modalHeight?: SplitModalHeight;
  modalMinHeight?: SplitModalMinHeight;
  modalWidth?: SplitModalWidth;
  showExpandButton?: boolean;
  drawerWidth?: SplitDrawerWidth;
  drawerStorageKey?: string;
  entitySingular?: string;
  detailActions: ReactNode;
  navigationSlot?: ReactNode;
  layoutMode?: SplitLayoutMode;
  /**
   * Cuando es true, el panel se renderiza con estilos de drawer lateral
   * (posición fixed a la derecha, backdrop) en lugar de inline.
   */
  isDrawerStyle?: boolean;
  /**
   * Cuando es true, el panel se renderiza centrado como un Modal Dialog emergente con backdrop.
   */
  isModalStyle?: boolean;
  selected: T | null;
  onExpandNavigate?: (selectedItem: T) => void;
  setIsNavigatedView: (value: boolean) => void;
  setIsMaximized: (value: boolean | ((prev: boolean) => boolean)) => void;
  onClose: () => void | Promise<void>;
  onBack?: () => void | Promise<void>;
  editSlot?: ReactNode;
  detailSlot?: ReactNode;
  hasTabs?: boolean;
  detailHeaderBorder?: boolean;
  detailHeaderNoBottomPadding?: boolean;
  detailHeaderClassName?: string;
  detailHeaderHeight?: number | string;
}

/**
 * SplitInlineDetailView:
 * Renderiza editSlot / detailSlot manteniendo una estructura estable en el árbol de React.
 * Independientemente de si se visualiza como 'modal', 'drawer', 'split', 'split-full' o 'navigatedView' (fullscreen),
 * `editSlot` NUNCA se desmonta ni se destruye su instancia, preservando el estado de formulario intacto.
 */
export function SplitInlineDetailView<T>({
  isNavigatedView,
  isMaximized,
  title = '',
  expandedMaxWidth,
  modalHeight = 'standard',
  modalMinHeight,
  modalWidth,
  showExpandButton = true,
  drawerWidth,
  drawerStorageKey,
  entitySingular,
  detailActions,
  navigationSlot,
  layoutMode = 'split',
  isDrawerStyle = false,
  isModalStyle = false,
  selected,
  onExpandNavigate,
  setIsNavigatedView,
  setIsMaximized,
  onClose,
  onBack,
  editSlot,
  detailSlot,
  hasTabs,
  detailHeaderBorder,
  detailHeaderNoBottomPadding,
  detailHeaderClassName,
  detailHeaderHeight,
}: SplitInlineDetailViewProps<T>) {
  const activeSlot = editSlot ?? detailSlot;
  const isExpanded = isMaximized || isNavigatedView;
  const wasExpandedRef = useRef(false);

  const isDrawerActive = isDrawerStyle && !isNavigatedView;
  const drawerContainerRef = useRef<HTMLDivElement | null>(null);

  const isTopmostDetailPanel = useCallback(() => {
    const currentPanel = drawerContainerRef.current;
    if (!currentPanel || typeof document === 'undefined') return false;

    const detailLayers = document.querySelectorAll<HTMLElement>(
      '[data-slot="splitlayout-detail"], [data-slot="drawer-popup"]'
    );
    return detailLayers.length > 0 && detailLayers[detailLayers.length - 1] === currentPanel;
  }, []);

  const resolvedDrawerWidth = useMemo(
    () => resolveDrawerWidth(drawerWidth),
    [drawerWidth]
  );

  const effectiveStorageKey = useMemo(() => {
    if (drawerStorageKey) return drawerStorageKey;
    if (entitySingular && typeof entitySingular === 'string') {
      const cleanEntity = entitySingular
        .toLowerCase()
        .trim()
        .normalize('NFD')
        .replace(/[\u0300-\u036f]/g, '')
        .replace(/[^a-z0-9]+/g, '_');
      if (cleanEntity) return `sataxis_drawer_width_${cleanEntity}`;
    }
    if (typeof window !== 'undefined' && window.location.pathname) {
      const cleanPath = window.location.pathname.replace(/^\/|\/$/g, '').replace(/[^a-z0-9]+/g, '_');
      if (cleanPath) return `sataxis_drawer_width_${cleanPath}`;
    }
    return 'sataxis_split_drawer_width';
  }, [drawerStorageKey, entitySingular]);

  const {
    size: drawerWidthState,
    isDragging: isDrawerDragging,
    handlePointerDown: handleDrawerResizeStart,
    resetSize: resetDrawerSize,
  } = useDrawerResize({
    direction: 'right',
    initialSize: resolvedDrawerWidth.px,
    minWidth: 380,
    maxWidth: typeof window !== 'undefined' ? Math.max(380, window.innerWidth - 32) : 1400,
    storageKey: effectiveStorageKey,
    targetRef: drawerContainerRef,
    enabled: isDrawerActive && !isMaximized,
  });

  useEffect(() => {
    if (isExpanded) {
      wasExpandedRef.current = true;
    }
  }, [isExpanded]);

  const handleToggleExpand = useCallback(async () => {
    // Si ya está en pantalla completa (vista navegada), volver atrás
    if (isNavigatedView) {
      if (onBack) {
        await onBack();
      } else {
        setIsNavigatedView(false);
      }
      return;
    }

    // El drawer conserva su contexto y se expande dentro de la misma superficie.
    if (layoutMode === 'drawer' || isDrawerStyle) {
      setIsMaximized((prev) => !prev);
      return;
    }

    // Los modos navegables cambian a la vista de detalle a pantalla completa.
    if (
      layoutMode === 'fullscreen' ||
      layoutMode === 'split-full' ||
      layoutMode === 'modal' ||
      isModalStyle
    ) {
      if (onExpandNavigate && selected) {
        onExpandNavigate(selected);
      } else {
        setIsNavigatedView(true);
      }
    } else {
      setIsMaximized((prev) => !prev);
    }
  }, [isNavigatedView, onBack, layoutMode, isDrawerStyle, isModalStyle, onExpandNavigate, selected, setIsNavigatedView, setIsMaximized]);

  // Escape actúa únicamente sobre el panel de detalle superior. Así, un drawer
  // anidado se cierra sin cerrar también la ficha que lo contiene.
  useKeyboardShortcuts(
    useMemo(
      () => ({
        Escape: {
          preventDefault: false,
          action: (event: KeyboardEvent) => {
            if (!isTopmostDetailPanel()) return;

            event.preventDefault();
            if (isNavigatedView) {
              void handleToggleExpand();
            } else {
              void onClose();
            }
          },
        },
      }),
      [handleToggleExpand, isNavigatedView, isTopmostDetailPanel, onClose]
    ),
    {
      enabled: Boolean(activeSlot),
      ignoreFormInputs: layoutMode !== 'fullscreen',
      ignoreWhenDialogOpen: false,
    }
  );

  const isAutoModal = isModalStyle && !isNavigatedView && modalHeight === 'auto';
  const { cardRef, headerRef, contentMeasureRef } = useAutoModalHeight({
    enabled: isAutoModal,
  });

  const shouldAnimate = !wasExpandedRef.current;
  const maxWidthConfig = resolveExpandedMaxWidth(expandedMaxWidth || 'extra-wide');
  const modalWidthConfig = isModalStyle ? resolveModalWidth(modalWidth) : undefined;
  const heightConfig = isModalStyle ? resolveModalHeight(modalHeight) : undefined;
  const minHeightConfig = isModalStyle && modalMinHeight !== undefined
    ? resolveModalMinHeight(modalMinHeight)
    : undefined;

  return (
    <>
      {/* Backdrop para Drawer y Modal (se oculta suavemente al expandir a pantalla completa) */}
      {(isDrawerStyle || isModalStyle) && !isNavigatedView && (
        <div
          className={cn(
            "fixed inset-0 bg-black/20 /*backdrop-blur-[1px]*/ z-40 transition-opacity",
            shouldAnimate ? "sataxis-backdrop-animate-in" : "duration-0 transition-none"
          )}
          onClick={onClose}
        />
      )}

      {/* Contenedor Exterior: Mantiene siempre la misma posición y jerarquía del árbol React */}
      <div
        ref={drawerContainerRef}
        data-slot="splitlayout-detail"
        role={isDrawerStyle || isModalStyle ? "dialog" : undefined}
        aria-modal={isDrawerStyle || isModalStyle ? "true" : undefined}
        className={cn(
          isNavigatedView
            ? "min-h-0 flex-1 flex flex-col w-full overflow-y-auto sataxis-custom-scrollbar bg-transparent duration-0 transition-none"
            : isModalStyle
              ? "fixed inset-0 z-50 flex items-center justify-center p-4 sm:p-6 md:p-8 pointer-events-none duration-0 transition-none"
              : isDrawerStyle
                ? cn(
                  "fixed top-2 right-2 bottom-2 z-50 flex flex-col overflow-hidden bg-[#fffefe] border border-soft rounded-2xl shadow-2xl",
                  shouldAnimate && "sataxis-drawer-animate-in",
                  isDrawerDragging && "isResizing"
                )
                : "min-h-0 flex flex-col overflow-hidden mx-2 flex-1 transition-all duration-0 bg-[#fffefe] border border-soft rounded-2xl squircle shadow-xs"
        )}
        style={
          isDrawerActive
            ? {
              width: isMaximized
                ? '92vw'
                : drawerWidthState !== null
                  ? `${drawerWidthState}px`
                  : resolvedDrawerWidth.css,
              maxWidth: '96vw',
              ...(isDrawerDragging ? { transition: 'none !important' } : {}),
            }
            : undefined
        }
      >
        {isDrawerActive && !isMaximized && (
          <DrawerResizeHandle
            direction="right"
            isDragging={isDrawerDragging}
            onPointerDown={handleDrawerResizeStart}
            onDoubleClick={resetDrawerSize}
          />
        )}
        {/* Contenedor Interior */}
        <div
          ref={cardRef}
          className={cn(
            "flex flex-col",
            !(isModalStyle && (minHeightConfig?.className || minHeightConfig?.style)) && "min-h-0",
            (isNavigatedView || !isModalStyle) && "flex-1",
            isNavigatedView
              ? cn("w-full mx-auto p-0 pb-0 duration-0 transition-none", maxWidthConfig.className)
              : isModalStyle
                ? cn(
                  "pointer-events-auto w-full overflow-hidden border border-soft rounded-2xl shadow-2xl",
                  heightConfig?.className,
                  minHeightConfig?.className,
                  shouldAnimate ? "animate-in zoom-in-95 [animation-duration:150ms]" : undefined,
                  modalWidthConfig?.className
                )
                : "w-full overflow-hidden"
          )}
          style={
            isNavigatedView
              ? maxWidthConfig.style
              : isModalStyle
                ? {
                  ...modalWidthConfig?.style,
                  ...heightConfig?.style,
                  ...minHeightConfig?.style,
                  background: "linear-gradient(180deg, rgba(255, 254, 254, .99) 75%, rgba(243, 242, 245, .99) 100%)",
                }
                : undefined
          }
          onClick={isModalStyle ? (e) => e.stopPropagation() : undefined}
        >
          {!isNavigatedView && (
            <div ref={headerRef} className="shrink-0">
              <SplitDetailHeader
                title={title}
                detailActions={detailActions}
                navigationSlot={navigationSlot}
                isMaximized={isMaximized}
                layoutMode={layoutMode}
                showExpandButton={showExpandButton}
                onToggleExpand={handleToggleExpand}
                onClose={onClose}
                borderBottom={detailHeaderBorder !== undefined ? detailHeaderBorder : !hasTabs}
                noBottomPadding={detailHeaderNoBottomPadding !== undefined ? detailHeaderNoBottomPadding : Boolean(hasTabs)}
                className={detailHeaderClassName}
                height={detailHeaderHeight ?? (hasTabs ? 34 : 37)}
              />
            </div>
          )}
          <div className={cn(
            "flex-1 min-h-0 flex flex-col w-full",
            isNavigatedView
              ? "overflow-visible"
              : hasTabs
                ? "overflow-hidden"
                : "overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar"
          )}>
            <div
              ref={contentMeasureRef}
              className="w-full flex-1 min-h-0 h-full flex flex-col"
            >
              {activeSlot ? (
                activeSlot
              ) : (
                <div className="flex-1 flex flex-col items-center justify-center p-8 text-center select-none min-h-[300px]">
                  <div className="size-12 rounded-2xl bg-slate-100 border border-slate-200/80 flex items-center justify-center text-slate-400 mb-3.5 shadow-2xs">
                    <MousePointerClickIcon className="size-5 text-slate-500" />
                  </div>
                  <h3 className="text-sm font-semibold text-slate-800 m-0">
                    Ningún elemento seleccionado
                  </h3>
                  <p className="text-xs text-slate-500 mt-1.5 max-w-xs leading-relaxed">
                    Por favor, seleccione un elemento de la lista para visualizar sus detalles o editarlo.
                  </p>
                </div>
              )}
            </div>
          </div>
        </div>
      </div>
    </>
  );
}
