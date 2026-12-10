import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { useSidebar } from '@/components/ui/sidebar';
import { useSidePanel } from '@/shared/context/SidePanelContext';
import { ChevronRight, MoreHorizontal, PanelLeftOpenIcon } from 'lucide-react';
import React, { createContext, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useProjectedContent } from '../useProjectedContent';
import { useLocation, useNavigate } from 'react-router-dom';

export interface BreadcrumbItem {
  label: string;
  onClick?: () => void;
}

export interface BreadcrumbsProps {
  items: BreadcrumbItem[];
  className?: string;
  maxVisibleItems?: number;
}

interface BreadcrumbActionsContextType {
  actions: ReactNode;
  setActions: React.Dispatch<React.SetStateAction<ReactNode>>;
  globalActions: ReactNode;
  routePending: boolean;
  setRoutePending: React.Dispatch<React.SetStateAction<boolean>>;
  onBack: (() => void) | null;
  setOnBack: React.Dispatch<React.SetStateAction<(() => void) | null>>;
  title: string | null;
  setTitle: React.Dispatch<React.SetStateAction<string | null>>;
  items: BreadcrumbItem[];
  setItems: React.Dispatch<React.SetStateAction<BreadcrumbItem[]>>;
}

const BreadcrumbActionsContext = createContext<BreadcrumbActionsContextType | null>(null);
const BreadcrumbNavigationContext = createContext<Pick<BreadcrumbActionsContextType, 'onBack' | 'title' | 'setItems'> | null>(null);

export function BreadcrumbActionsProvider({ children, globalActions = null }: { children: ReactNode; globalActions?: ReactNode }) {
  const [actions, setActions] = useState<ReactNode>(null);
  const [routePending, setRoutePending] = useState(false);
  const [onBack, setOnBack] = useState<(() => void) | null>(null);
  const [title, setTitle] = useState<string | null>(null);
  const [items, setItems] = useState<BreadcrumbItem[]>([]);
  const navigation = useMemo(() => ({ onBack, title, setItems }), [onBack, title]);
  return (
    <BreadcrumbNavigationContext.Provider value={navigation}>
      <BreadcrumbActionsContext.Provider value={{ actions, setActions, globalActions, routePending, setRoutePending, onBack, setOnBack, title, setTitle, items, setItems }}>
        {children}
      </BreadcrumbActionsContext.Provider>
    </BreadcrumbNavigationContext.Provider>
  );
}

export function useBreadcrumbActions() {
  return useContext(BreadcrumbActionsContext);
}

/** El layout calcula la navegación sin suscribirse a los botones que proyecta la página. */
export function useBreadcrumbNavigation() {
  return useContext(BreadcrumbNavigationContext);
}

export function BreadcrumbsList({ items, maxVisibleItems }: { items: BreadcrumbItem[]; maxVisibleItems?: number }) {
  const { isMobile } = useSidebar();
  const effectiveMaxVisible = isMobile ? 2 : (maxVisibleItems ?? 5);
  const shouldCollapse = items.length > effectiveMaxVisible;
  const firstItem = items[0];
  const lastItem = items[items.length - 1];
  const hiddenItems = shouldCollapse ? items.slice(1, -1) : [];

  if (!items || items.length === 0) return null;

  return (
    <div className="flex items-center gap-1 min-w-0 overflow-hidden text-sm">
      {!shouldCollapse ? (
        items.map((item, index) => {
          const isLast = index === items.length - 1;
          const isFirst = index === 0;
          return (
            <React.Fragment key={index}>
              {index > 0 && <span className="text-zinc-300 select-none shrink-0">/</span>}
              {item.onClick && !isLast ? (
                <button
                  type="button"
                  onClick={item.onClick}
                  className={`px-1 py-0.5 text-zinc-700 ${isFirst ? 'text-secondary-color max-w-[140px]' : 'hover:bg-zinc-200/80 max-w-[180px]'
                    } cursor-pointer rounded-md font-semibold truncate border-none bg-transparent transition-colors min-w-0 shrink`}
                  title={item.label}
                >
                  {item.label}
                </button>
              ) : (
                <span
                  className={`px-1 py-0.5 font-semibold truncate ${isLast ? 'text-zinc-900 font-bold max-w-[200px]' : 'text-zinc-500 max-w-[140px]'
                    } min-w-0 shrink`}
                  title={item.label}
                >
                  {item.label}
                </span>
              )}
            </React.Fragment>
          );
        })
      ) : (
        <>
          {firstItem && (
            firstItem.onClick ? (
              <button
                type="button"
                onClick={firstItem.onClick}
                className="px-1 py-0.5 text-secondary-color hover:bg-zinc-200/80 cursor-pointer rounded-md font-semibold truncate max-w-[120px] border-none bg-transparent transition-colors min-w-0 shrink"
                title={firstItem.label}
              >
                {firstItem.label}
              </button>
            ) : (
              <span className="px-1 py-0.5 text-secondary-color font-semibold truncate max-w-[120px] min-w-0 shrink" title={firstItem.label}>
                {firstItem.label}
              </span>
            )
          )}
          <span className="text-zinc-300 select-none shrink-0">/</span>
          <Popover>
            <PopoverTrigger asChild>
              <button
                type="button"
                className="px-1 py-0.5 text-secondary-color hover:bg-zinc-200/80 cursor-pointer rounded-md font-bold text-sm border-none bg-transparent transition-colors shrink-0"
                title="Mostrar niveles intermedios"
              >
                <MoreHorizontal className="w-3.5 h-3.5" />
              </button>
            </PopoverTrigger>
            <PopoverContent align="start" className="w-auto p-1 bg-white border border-soft shadow-md rounded-lg flex flex-col gap-0.5 z-50">
              {hiddenItems.map((item, hIdx) => (
                <button
                  key={hIdx}
                  type="button"
                  onClick={item.onClick}
                  disabled={!item.onClick}
                  className="px-2 py-1 text-left text-xs font-semibold text-zinc-700 hover:bg-zinc-100 rounded disabled:opacity-50 disabled:cursor-default"
                >
                  {item.label}
                </button>
              ))}
            </PopoverContent>
          </Popover>
          <span className="text-zinc-300 select-none shrink-0">/</span>
          {lastItem && (
            <span className="px-1 py-0.5 font-bold text-zinc-900 truncate max-w-[200px] min-w-0 shrink" title={lastItem.label}>
              {lastItem.label}
            </span>
          )}
        </>
      )}
    </div>
  );
}

export function AutoBreadcrumbs() {
  const ctx = useContext(BreadcrumbActionsContext);
  const location = useLocation();
  const navigate = useNavigate();

  const fallbackItems = useMemo(() => {
    if (ctx && ctx.items && ctx.items.length > 0) return ctx.items;
    const segments = location.pathname.split('/').filter(Boolean);
    if (segments.length === 0) return [{ label: 'Inicio' }];
    return segments.map((seg, idx) => ({
      label: seg === 'lab' ? 'Laboratorio' : seg === 'split' ? 'Split Layout Lab' : seg.charAt(0).toUpperCase() + seg.slice(1),
      onClick: idx < segments.length - 1 ? () => navigate('/' + segments.slice(0, idx + 1).join('/')) : undefined,
    }));
  }, [ctx, location.pathname, navigate]);

  const displayItems = (ctx && ctx.items && ctx.items.length > 0) ? ctx.items : fallbackItems;
  return <BreadcrumbsList items={displayItems} />;
}

export interface BreadcrumbActionsProps {
  children?: ReactNode;
  onBack?: () => void;
  title?: string;
}

/**
 * Sincroniza el fallback de una ruta lazy con las acciones del encabezado.
 * Mientras el hijo todavía no montó, evita pintar primero las acciones
 * globales y desplazarlas después cuando la pantalla registra las suyas.
 */
export function BreadcrumbActionsPending() {
  const setRoutePending = useContext(BreadcrumbActionsContext)?.setRoutePending;

  useLayoutEffect(() => {
    setRoutePending?.(true);
    return () => setRoutePending?.(false);
  }, [setRoutePending]);

  return null;
}

/** Alineación canónica para cualquier grupo proyectado en el encabezado. */
export function BreadcrumbActionGroup({ children }: { children: ReactNode }) {
  return (
    <div className="inline-grid grid-flow-col auto-cols-max items-center">
      {children}
    </div>
  );
}

function BreadcrumbPageActions({ children }: { children: ReactNode }) {
  const containerRef = useRef<HTMLSpanElement>(null);
  const [hasRenderedActions, setHasRenderedActions] = useState(false);

  useLayoutEffect(() => {
    const container = containerRef.current;
    if (!container) return;

    const isVisible = (element: Element) => {
      let current: Element | null = element;
      while (current && current !== container) {
        if (current.hasAttribute('hidden') || current.getAttribute('aria-hidden') === 'true' || current.classList.contains('hidden')) return false;
        const style = window.getComputedStyle(current);
        if (style.display === 'none' || style.visibility === 'hidden') return false;
        current = current.parentElement;
      }
      // No usar geometría acá: el propio slot empieza oculto mientras decide
      // si tiene contenido. Medir rectángulos en ese estado siempre devuelve 0
      // y deja acciones válidas (por ejemplo, "Crear") ocultas para siempre.
      return true;
    };
    const updateVisibility = () => {
      const candidates = container.querySelectorAll('button, a[href], input, select, textarea, [role="button"]');
      const hasInteractiveContent = Array.from(candidates).some(isVisible);
      const textWalker = document.createTreeWalker(container, NodeFilter.SHOW_TEXT);
      let hasTextContent = false;
      for (let node = textWalker.nextNode(); node; node = textWalker.nextNode()) {
        if (node.textContent?.trim() && node.parentElement && isVisible(node.parentElement)) {
          hasTextContent = true;
          break;
        }
      }
      setHasRenderedActions(hasInteractiveContent || hasTextContent);
    };

    updateVisibility();
    if (typeof MutationObserver === 'undefined') return;

    const observer = new MutationObserver(updateVisibility);
    observer.observe(container, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ['class', 'hidden', 'aria-hidden', 'style'] });
    return () => observer.disconnect();
  }, [children]);

  return (
    <span
      ref={containerRef}
      className={`${hasRenderedActions ? 'inline-grid' : 'hidden'} ml-1 grid-flow-col auto-cols-max items-center gap-1 border-l border-soft pl-2`}
    >
      {children}
    </span>
  );
}

export function BreadcrumbActions({ children, onBack, title }: BreadcrumbActionsProps) {
  const ctx = useContext(BreadcrumbActionsContext);
  const setActions = ctx?.setActions;
  const setOnBack = ctx?.setOnBack;
  const setTitle = ctx?.setTitle;
  const actions = useProjectedContent(children);
  const currentOnBack = useRef(onBack);
  useLayoutEffect(() => { currentOnBack.current = onBack; }, [onBack]);
  const handleBack = useCallback(() => currentOnBack.current?.(), []);
  const hasBack = Boolean(onBack);
  // Proyectar las acciones antes del primer paint evita que las acciones
  // globales (por ejemplo, la campana) se dibujen solas y luego se desplacen
  // cuando aparece el botón de la pantalla.
  useLayoutEffect(() => {
    setActions?.(actions);
  }, [actions, setActions]);

  useLayoutEffect(() => {
    setOnBack?.(hasBack ? () => handleBack : null);
    setTitle?.(title ?? null);
  }, [setOnBack, setTitle, handleBack, hasBack, title]);

  // Cambiar los botones no cierra ni vuelve a registrar la navegación.
  useLayoutEffect(() => () => {
    setActions?.(null);
    setOnBack?.(null);
    setTitle?.(null);
  }, [setActions, setOnBack, setTitle]);

  return null;
}

export function Breadcrumbs({ items, className = '', maxVisibleItems = 5 }: BreadcrumbsProps) {
  const { open, openMobile, isMobile, toggleSidebar } = useSidebar();
  let hasActiveLeftPanel = false;
  try {
    const sidePanel = useSidePanel();
    hasActiveLeftPanel = Boolean(sidePanel?.isLeftOpen && sidePanel?.leftPanelConfig?.content);
  } catch {
    // Fuera de SidePanelProvider
  }
  const showOpenButton = (isMobile ? !openMobile : !open) && !hasActiveLeftPanel;
  const ctx = useContext(BreadcrumbActionsContext);

  // En desktop: hasta 4 niveles se muestran uno al lado del otro. Si hay > 5 , colapsa con [...].
  // En mobile: si hay más de 2 niveles, colapsa automáticamente con [...] para no desbordar.
  const effectiveMaxVisible = isMobile ? 2 : maxVisibleItems;
  const shouldCollapse = items.length > effectiveMaxVisible;
  const firstItem = items[0];
  const lastItem = items[items.length - 1];
  const hiddenItems = shouldCollapse ? items.slice(1, -1) : [];

  return (
    <nav
      aria-label="Breadcrumb"
      className={`grid grid-cols-[minmax(0,1fr)_auto] border-b px-4 py-2 pr-2 min-h-[36px] h-[36px] border-soft items-center gap-1 text-sm font-semibold select-none ${className}`}
    >
      <div className="flex items-center gap-1 min-w-0 overflow-hidden">
        {showOpenButton && (
          <button
            type="button"
            onClick={toggleSidebar}
            title="Abrir menú"
            aria-label="Abrir menú"
            className="mr-1 p-0 border-none rounded-none bg-transparent text-secondary-color hover:text-primary-color transition-colors flex items-center justify-center shrink-0"
          >
            <PanelLeftOpenIcon className="w-3.5 h-3.5" />
          </button>
        )}

        {!shouldCollapse ? (
          items.map((item, index) => {
            const isLast = index === items.length - 1;
            const isFirst = index === 0;
            return (
              <React.Fragment key={index}>
                {index > 0 && <span className="text-zinc-300 select-none shrink-0">/</span>}
                {item.onClick && !isLast ? (
                  <button
                    type="button"
                    onClick={item.onClick}
                    className={`px-1.5 py-0.5 text-zinc-700 ${isFirst ? 'text-secondary-color max-w-[180px] md:max-w-[240px] lg:max-w-[300px]' : 'hover:bg-zinc-200/80 max-w-[220px] md:max-w-[340px] lg:max-w-[460px] xl:max-w-[560px]'
                      } cursor-pointer rounded-md font-bold truncate text-sm border-none bg-transparent transition-colors min-w-0 shrink`}
                    title={item.label}
                  >
                    {item.label}
                  </button>
                ) : (
                  <span
                    className={`px-1.5 py-0.5 font-bold truncate ${isLast
                      ? 'text-zinc-900 max-w-[280px] md:max-w-[450px] lg:max-w-[650px] xl:max-w-[800px]'
                      : isFirst
                        ? 'text-secondary-color max-w-[180px] md:max-w-[240px] lg:max-w-[300px]'
                        : 'text-zinc-500 max-w-[220px] md:max-w-[340px] lg:max-w-[460px] xl:max-w-[560px]'
                      } text-sm min-w-0 shrink`}
                    title={item.label}
                  >
                    {item.label}
                  </span>
                )}
              </React.Fragment>
            );
          })
        ) : (
          <>
            {/* Primer nivel (Raíz / Módulo) */}
            {firstItem && (
              firstItem.onClick ? (
                <button
                  type="button"
                  onClick={firstItem.onClick}
                  className="px-1.5 py-0.5 text-secondary-color hover:bg-zinc-200/80 cursor-pointer rounded-md font-bold truncate max-w-[180px] md:max-w-[260px] lg:max-w-[320px] text-sm border-none bg-transparent transition-colors min-w-0 shrink"
                  title={firstItem.label}
                >
                  {firstItem.label}
                </button>
              ) : (
                <span
                  className="px-1.5 py-0.5 text-secondary-color font-bold truncate max-w-[180px] md:max-w-[260px] lg:max-w-[320px] text-sm min-w-0 shrink"
                  title={firstItem.label}
                >
                  {firstItem.label}
                </span>
              )
            )}

            <span className="text-zinc-300 select-none shrink-0">/</span>

            {/* Icono / Popover de niveles intermedios */}
            <Popover>
              <PopoverTrigger asChild>
                <button
                  type="button"
                  aria-label="Ver niveles intermedios"
                  title="Ver niveles intermedios"
                  className="flex items-center justify-center h-5 w-6 px-1 rounded-md text-zinc-500 hover:text-zinc-800 hover:bg-zinc-200/80 transition-colors border-none bg-transparent cursor-pointer shrink-0"
                >
                  <MoreHorizontal className="w-4 h-4" />
                </button>
              </PopoverTrigger>
              <PopoverContent
                align="start"
                sideOffset={6}
                className="w-auto min-w-[240px] max-w-[400px] p-2 bg-white border border-soft rounded-xl shadow-lg z-50 flex flex-col gap-1"
              >
                <div className="text-[11px] font-semibold uppercase tracking-wider text-secondary-color px-2 py-1 select-none border-b border-soft">
                  Niveles intermedios
                </div>
                <div className="flex flex-col gap-0.5 py-1">
                  {hiddenItems.map((hiddenItem, idx) => (
                    <div key={idx} className="flex items-center gap-1.5 px-2 py-1 rounded-md hover:bg-zinc-100/80 transition-colors">
                      <ChevronRight className="w-3.5 h-3.5 text-zinc-400 shrink-0" />
                      {hiddenItem.onClick ? (
                        <button
                          type="button"
                          onClick={hiddenItem.onClick}
                          className="text-left text-xs font-semibold text-zinc-700 hover:text-zinc-900 truncate w-full border-none bg-transparent cursor-pointer p-0"
                          title={hiddenItem.label}
                        >
                          {hiddenItem.label}
                        </button>
                      ) : (
                        <span className="text-xs font-semibold text-zinc-600 truncate" title={hiddenItem.label}>
                          {hiddenItem.label}
                        </span>
                      )}
                    </div>
                  ))}
                </div>
              </PopoverContent>
            </Popover>

            <span className="text-zinc-300 select-none shrink-0">/</span>

            {/* Último nivel (Ítem activo) */}
            {lastItem && (
              <span
                className="px-1.5 py-0.5 font-bold truncate text-zinc-900 max-w-[280px] md:max-w-[450px] lg:max-w-[650px] xl:max-w-[800px] text-sm min-w-0"
                title={lastItem.label}
              >
                {lastItem.label}
              </span>
            )}
          </>
        )}
      </div>

      {(ctx?.actions || ctx?.globalActions) && (
        <div className={`inline-grid w-fit justify-self-end grid-flow-col auto-cols-max items-center gap-1 shrink-0 ${ctx.routePending ? 'invisible' : ''}`}>
          {ctx.globalActions}
          {ctx.actions && (
            <BreadcrumbPageActions>
              {ctx.actions}
            </BreadcrumbPageActions>
          )}
        </div>
      )}
    </nav>
  );
}

export default Breadcrumbs;
