import { useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import { Eye, Loader2, RefreshCw, type LucideIcon } from 'lucide-react';
import { DropdownTriggerButton } from '@/components/ui/DropdownListLayout';
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu';
import type { EntityOperationView } from '@/shared/governed-operations/entityOperationNavigation';
import { UiTooltip } from '@/components/tooltip/tooltip';

export interface EntityOperationMenuAction<View extends string = EntityOperationView> {
  view: View;
  label: string;
  Icon: LucideIcon;
  disabled: boolean;
  tooltip: string;
}

const menuHeightTransition = { duration: 0.34, ease: [0.16, 1, 0.3, 1] } as const;

function stopRowInteraction(event: { stopPropagation: () => void }) {
  event.stopPropagation();
}

/** El menú vive fuera de la fila: un refresco no lo desmonta ni pierde su foco. */
export function EntityOperationMenu<View extends string = EntityOperationView>({
  taskId, anchor, actions, loading, error, taskLink, onSelect, onClose, onRefresh,
  inlineViews, inlineContent, onInlineOpen, onInlineDismiss,
}: {
  taskId: string;
  anchor?: HTMLElement;
  actions: EntityOperationMenuAction<View>[];
  loading: boolean;
  error: boolean;
  taskLink: ReactNode;
  onSelect: (view: View | 'status') => void;
  onClose: () => void;
  onRefresh: () => void;
  inlineViews?: readonly View[];
  inlineContent?: (view: View, controls: { cancel: () => void; close: () => void }) => ReactNode;
  onInlineOpen?: (view: View) => void;
  onInlineDismiss?: (view: View) => void;
}) {
  const selected = useRef(false);
  const [open, setOpen] = useState(true);
  const [inlineView, setInlineView] = useState<View | null>(null);
  const [heightAnimating, setHeightAnimating] = useState(false);
  const findAnchor = () => anchor?.isConnected ? anchor
    : [...document.querySelectorAll<HTMLElement>('[data-operation-trigger]')]
      .find(element => element.dataset.operationTrigger?.split(' ').includes(taskId));
  const [rect, setRect] = useState(() => anchor?.getBoundingClientRect());
  useLayoutEffect(() => {
    const update = () => {
      const next = findAnchor()?.getBoundingClientRect();
      if (next) setRect(previous => previous?.x === next.x && previous?.y === next.y
        && previous?.width === next.width && previous?.height === next.height ? previous : next);
    };
    update();
    window.addEventListener('resize', update);
    window.addEventListener('scroll', update, true);
    return () => { window.removeEventListener('resize', update); window.removeEventListener('scroll', update, true); };
  }, [anchor, taskId]);
  const closeForSelection = () => { selected.current = true; setOpen(false); };
  const closeInline = () => { selected.current = true; setOpen(false); onClose(); };
  const select = (view: View | 'status') => {
    if (inlineContent && inlineViews?.includes(view as View)) {
      onInlineOpen?.(view as View);
      setInlineView(view as View);
      return;
    }
    closeForSelection();
    onSelect(view);
  };
  // El formulario inline debe permitir la confirmación global de descarte.
  return <DropdownMenu modal={!inlineView} open={open} onOpenChange={next => {
    if (!next && inlineView) { setOpen(true); return; }
    setOpen(next);
    if (!next && !selected.current) onClose();
  }}>
    <DropdownMenuTrigger asChild>
      <DropdownTriggerButton tabIndex={-1} aria-hidden="true" className="pointer-events-none fixed opacity-0"
        style={{ left: rect?.left ?? 0, top: rect?.top ?? 0, width: rect?.width ?? 0, height: rect?.height ?? 0 }} />
    </DropdownMenuTrigger>
    <DropdownMenuContent aria-label={inlineView ? 'Confirmar reintento' : 'Acciones de la tarea'} aria-labelledby={undefined} align="start" side="bottom" sideOffset={6}
      className={`min-w-0 max-w-[calc(100vw-2rem)] overflow-hidden p-1 text-primary-color ${inlineView ? 'z-[9998]' : ''}`}
      onPointerDown={stopRowInteraction}
      onClick={stopRowInteraction}
      onDoubleClick={stopRowInteraction}
      onPointerDownOutside={event => {
        if (!inlineView) return;
        event.preventDefault();
        onInlineDismiss?.(inlineView);
      }}
      onEscapeKeyDown={event => {
        if (!inlineView) return;
        event.preventDefault();
        onInlineDismiss?.(inlineView);
      }}
      onCloseAutoFocus={event => { event.preventDefault(); if (!selected.current) findAnchor()?.focus(); }}>
      <motion.div
        layout
        initial={false}
        animate={{ width: inlineView ? 400 : 240 }}
        transition={{ layout: menuHeightTransition, width: menuHeightTransition }}
        onLayoutAnimationStart={() => setHeightAnimating(true)}
        onLayoutAnimationComplete={() => setHeightAnimating(false)}
        className={`max-w-[calc(100vw-2.5rem)] overflow-x-hidden overscroll-contain ${!inlineView && !heightAnimating ? 'max-h-72 overflow-y-auto' : 'overflow-y-hidden'}`}>
        <AnimatePresence initial={false} mode="popLayout">
          {inlineView && inlineContent ? <motion.div key={inlineView} layout="position"
            initial={{ opacity: 0, x: 18 }} animate={{ opacity: 1, x: 0 }} exit={{ opacity: 0, x: 12 }}
            transition={{ duration: 0.3, ease: [0.16, 1, 0.3, 1] }}>
            {inlineContent(inlineView, { cancel: closeInline, close: closeInline })}
          </motion.div> : loading ? <motion.div key="loading" layout="position" role="status" aria-label="Cargando acciones"
            className="flex h-20 w-full items-center justify-center"
            initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }}
            transition={{ opacity: { duration: 0.12 } }}>
            <Loader2 className="size-5 animate-spin text-secondary-color" aria-hidden="true" />
          </motion.div> : <motion.div key="actions" layout="position"
            initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }}
            transition={{ opacity: { duration: 0.14, delay: 0.04 } }}>
            {actions.map(({ view, label, Icon, disabled, tooltip }) => <UiTooltip key={view} text={tooltip} side="right" triggerClassName="flex w-full">
              <DropdownMenuItem disabled={disabled}
              className="w-full gap-2.5 py-2" onSelect={event => { event.preventDefault(); select(view); }}>
              <Icon className="size-4 shrink-0 text-secondary-color" aria-hidden="true" /><span>{label}</span>
              </DropdownMenuItem>
            </UiTooltip>)}
            {error && <DropdownMenuItem className="gap-2.5 py-2" onSelect={() => onRefresh()}>
              <RefreshCw className="size-4 text-secondary-color" />Actualizar acciones
            </DropdownMenuItem>}
            {(actions.length > 0 || error) && <DropdownMenuSeparator />}
            <DropdownMenuItem className="gap-2.5 py-2" onSelect={event => { event.preventDefault(); select('status'); }}>
              <Eye className="size-4 text-secondary-color" aria-hidden="true" />Ver estado
            </DropdownMenuItem>
            <DropdownMenuItem asChild className="w-full gap-2.5 py-2" onClick={closeForSelection}
              onSelect={event => { event.preventDefault(); closeForSelection(); }}>
              {taskLink}
            </DropdownMenuItem>
          </motion.div>}
        </AnimatePresence>
      </motion.div>
    </DropdownMenuContent>
  </DropdownMenu>;
}
