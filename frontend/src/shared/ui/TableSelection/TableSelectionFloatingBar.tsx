import { UiTooltip } from '@/components/tooltip/tooltip';
import {
  Command,
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
  CommandSeparator,
  CommandShortcut,
} from '@/components/ui/command';
import { cn } from '@/lib/utils';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { FloatingContainer } from '@/shared/ui/FloatingContainer';
import type { SelectionActionOption, SelectionActionVariant } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { Check, ChevronLeft, ChevronRight, Command as CommandIcon, Loader2, X } from 'lucide-react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useTableSelection } from './TableSelectionContext';
import { getActionDisabledState } from './selectionActionUtils';

export interface TableSelectionFloatingBarProps<T = any> {
  /** Acciones a ejecutar sobre los elementos seleccionados (soporta estructura jerárquica con `children`) */
  actions?:
  | SelectionActionOption[]
  | ((context: {
    selectedIds: (string | number)[];
    selectedItems: T[];
    clearSelection: () => void;
  }) => SelectionActionOption[]);
  /** Posición del contenedor flotante */
  floatingPosition?: 'bottom-center' | 'top-center' | 'bottom-right' | 'bottom-left';
  /** Offset en píxeles desde el borde de la pantalla */
  offset?: number;
  /** Z-index del contenedor flotante */
  zIndex?: number;
  /** Etiqueta singular/plural personalizada para el contador de selección */
  entityName?: { singular: string; plural: string };
  /** Etiqueta del botón de acciones agrupadas (por defecto 'Acciones') */
  actionsButtonLabel?: string;
  /** Si true, agrupa las acciones en el botón que abre el CommandDialog flotante (por defecto true) */
  collapseActionsToCommand?: boolean;
}

const ACTION_VARIANTS: Record<SelectionActionVariant, string> = {
  danger: 'bg-red-50 dark:bg-red-950/50 text-red-600 dark:text-red-400 hover:bg-red-100 dark:hover:bg-red-900/60 font-normal px-2.5 border border-red-200/60 dark:border-red-900/40',
  primary: 'bg-slate-900 dark:bg-slate-100 text-white dark:text-slate-900 hover:bg-slate-800 dark:hover:bg-white/90 font-normal px-3 border-none shadow-xs',
  outline: 'border border-soft bg-white  text-slate-800 dark:text-slate-200 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-700 px-2.5 font-normal shadow-xs',
  ghost: 'text-slate-700 dark:text-slate-300 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 hover:text-slate-900 px-2.5 font-normal border-none',
  default: 'text-slate-700 dark:text-slate-300 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 hover:text-slate-900 px-2.5 font-normal border-none',
};

function filterActionCommand(value: string, search: string): number {
  const normalizedValue = normalizeSearchText(value);
  const normalizedSearch = normalizeSearchText(search);
  if (!normalizedSearch) return 1;
  if (normalizedValue.includes(normalizedSearch)) return 1;

  const terms = normalizedSearch.split(/\s+/).filter(Boolean);
  return terms.length > 1 && terms.every((term) => normalizedValue.includes(term)) ? 0.75 : 0;
}

function getActionVariantClasses(act: SelectionActionOption): string {
  const variant = act.variant ?? (act.isDanger ? 'danger' : act.isPrimary ? 'primary' : 'ghost');
  return ACTION_VARIANTS[variant] ?? ACTION_VARIANTS.ghost;
}

export function TableSelectionFloatingBar<T = any>({
  actions,
  floatingPosition = 'bottom-center',
  offset = 28,
  zIndex = 30,
  entityName = { singular: 'seleccionado', plural: 'seleccionados' },
  actionsButtonLabel = 'Acciones',
  collapseActionsToCommand = true,
}: TableSelectionFloatingBarProps<T>) {
  const { enabled, selectedIds, selectedItems, selectedCount, clearSelection } = useTableSelection<T>();

  // Pila de navegación para grupos anidados de acciones (guardamos los IDs para resolver siempre acciones frescas)
  const [navPath, setNavPath] = useState<string[]>([]);
  const [activeConfirmAction, setActiveConfirmAction] = useState<SelectionActionOption | null>(null);
  const [isBusy, setIsBusy] = useState(false);
  const [isCommandOpen, setIsCommandOpen] = useState(false);

  const barRef = useRef<HTMLDivElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  const lastWidthRef = useRef(0);
  const widthAnimationRef = useRef<Animation | null>(null);

  const isVisible = enabled && selectedCount > 0;

  // Reiniciar estado si se deseleccionan todos los elementos
  useEffect(() => {
    if (selectedCount === 0) {
      setNavPath([]);
      setActiveConfirmAction(null);
      setIsBusy(false);
      setIsCommandOpen(false);
    }
  }, [selectedCount]);

  // Atajo de teclado (Cmd+K / Ctrl+K) para abrir el CommandDialog de acciones cuando hay selección
  useEffect(() => {
    if (!isVisible || !collapseActionsToCommand) return;

    function handleKeyDown(event: KeyboardEvent) {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        event.stopPropagation();
        setIsCommandOpen((prev) => !prev);
      }
    }

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isVisible, collapseActionsToCommand]);

  const contextParam = useMemo(
    () => ({
      selectedIds,
      selectedItems,
      clearSelection,
    }),
    [selectedIds, selectedItems, clearSelection]
  );

  const resolvedActions = useMemo(() => {
    if (!actions) return [];
    if (typeof actions === 'function') {
      return actions(contextParam);
    }
    return actions;
  }, [actions, contextParam]);

  // Animación de ancho intrínseco al cambiar de nivel jerárquico o modo
  useLayoutEffect(() => {
    const bar = barRef.current;
    const content = contentRef.current;
    if (!bar || !content) return;

    const nextWidth = Math.ceil(content.getBoundingClientRect().width) + 16;
    const previousWidth = lastWidthRef.current || Math.ceil(bar.getBoundingClientRect().width);

    if (lastWidthRef.current > 0 && Math.abs(nextWidth - previousWidth) > 1) {
      widthAnimationRef.current?.cancel();
      const animation = bar.animate(
        [{ width: `${previousWidth}px` }, { width: `${nextWidth}px` }],
        {
          duration: 300,
          easing: 'cubic-bezier(0.23, 1, 0.32, 1)',
        }
      );
      widthAnimationRef.current = animation;
      animation.onfinish = () => {
        lastWidthRef.current = nextWidth;
        widthAnimationRef.current = null;
      };
    } else {
      lastWidthRef.current = nextWidth;
    }
  }, [navPath, activeConfirmAction, isBusy, selectedCount]);

  useEffect(() => {
    const content = contentRef.current;
    if (!content) return;

    const observer = new ResizeObserver(() => {
      if (widthAnimationRef.current?.playState === 'running') return;
      lastWidthRef.current = Math.ceil(content.getBoundingClientRect().width) + 16;
    });
    observer.observe(content);
    return () => {
      observer.disconnect();
      widthAnimationRef.current?.cancel();
    };
  }, []);

  const handleActionClick = useCallback(
    async (act: SelectionActionOption) => {
      const { isDisabled } = getActionDisabledState(act, selectedCount);
      if (isDisabled) return;

      if (act.children && act.children.length > 0) {
        setNavPath((prev) => [...prev, act.id]);
        return;
      }

      if (act.requiresConfirmation) {
        setActiveConfirmAction(act);
        return;
      }

      try {
        setIsBusy(true);
        if (act.onClick) {
          await act.onClick();
        } else if (act.onConfirm) {
          await act.onConfirm();
        }
      } finally {
        setIsBusy(false);
      }
    },
    [selectedCount]
  );

  const handleConfirmAction = useCallback(async () => {
    if (!activeConfirmAction) return;
    try {
      setIsBusy(true);
      if (activeConfirmAction.onConfirm) {
        await activeConfirmAction.onConfirm();
      } else if (activeConfirmAction.onClick) {
        await activeConfirmAction.onClick();
      }
    } finally {
      setIsBusy(false);
      setActiveConfirmAction(null);
    }
  }, [activeConfirmAction]);

  const handleCancelConfirm = useCallback(() => {
    setActiveConfirmAction(null);
  }, []);

  const handleBack = useCallback(() => {
    setNavPath((prev) => prev.slice(0, -1));
  }, []);

  // Resolver el grupo actual desde resolvedActions para que las etiquetas y contadores nunca queden desactualizados
  const currentGroup = useMemo(() => {
    if (navPath.length === 0) return null;
    let current: SelectionActionOption | null = null;
    let pool = resolvedActions;
    for (const stepId of navPath) {
      const found = pool.find((item) => item.id === stepId);
      if (!found) return null;
      current = found;
      pool = found.children || [];
    }
    return current;
  }, [navPath, resolvedActions]);

  const currentActions = currentGroup ? currentGroup.children || [] : resolvedActions;

  // Agrupamiento de acciones para el CommandDialog según sectionTitle
  const actionGroups = useMemo(() => {
    const groups = new Map<string, SelectionActionOption[]>();
    for (const act of currentActions) {
      const heading = act.sectionTitle || 'Acciones';
      const list = groups.get(heading) ?? [];
      list.push(act);
      groups.set(heading, list);
    }
    return Array.from(groups.entries());
  }, [currentActions]);

  if (!isVisible) return null;

  const countLabel =
    selectedCount === 1
      ? `1 ${entityName.singular}`
      : `${selectedCount} ${entityName.plural}`;

  return (
    <>
      <FloatingContainer
        open={isVisible}
        position={floatingPosition}
        offset={offset}
        zIndex={zIndex}
        className="pointer-events-auto"
      >
        <div
          ref={barRef}
          className={cn(
            'flex h-10 w-fit max-w-[calc(100vw-32px)] items-center justify-center overflow-hidden rounded-full',
            'bg-white',
            'shadow-sm px-4 pr-2 py-5 font-sans text-slate-800 dark:text-slate-100 select-none'
          )}
        >
          <div ref={contentRef} className="flex w-fit shrink-0 items-center justify-center gap-2">
            {isBusy ? (
              <div key="state-busy" className="inline-flex h-7 items-center gap-2 px-2 text-[12.5px] text-slate-600 dark:text-slate-300">
                <Loader2 className="size-3.5 animate-spin text-[#5e6ad2]" />
                <span>Procesando...</span>
              </div>
            ) : activeConfirmAction ? (
              /* Modo Confirmación Inline */
              <div key="state-confirm" className="flex items-center gap-2">
                <span className="text-[12.5px] font-normal text-slate-700 dark:text-slate-200 pl-1 whitespace-nowrap">
                  {activeConfirmAction.confirmationMessage || `¿Confirmas ${activeConfirmAction.label.toLowerCase()}?`}
                </span>
                <button
                  key="btn-confirm-submit"
                  type="button"
                  onClick={handleConfirmAction}
                  className={cn(
                    'inline-flex h-7 shrink-0 items-center gap-1 rounded-full px-2.5 text-[12px] font-medium transition-transform active:scale-[0.96] cursor-pointer border-none',
                    activeConfirmAction.variant === 'danger' || activeConfirmAction.isDanger
                      ? 'bg-red-600 hover:bg-red-700 text-white'
                      : 'bg-slate-900 dark:bg-slate-100 hover:bg-slate-800 dark:hover:bg-white/90 text-white dark:text-slate-900 shadow-xs'
                  )}
                >
                  {activeConfirmAction.confirmLabel !== undefined ? (
                    activeConfirmAction.confirmLabel
                  ) : (
                    <>
                      <Check className="size-3 stroke-[2.5]" />
                      <span>Aceptar</span>
                    </>
                  )}
                </button>
                {activeConfirmAction.discardLabel ? (
                  <button
                    key="btn-confirm-discard-custom"
                    type="button"
                    onClick={handleCancelConfirm}
                    className="inline-flex h-7 shrink-0 items-center justify-center rounded-full px-2.5 text-[12px] font-normal text-slate-600 dark:text-slate-300 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 transition-transform active:scale-[0.96] cursor-pointer border-none bg-transparent"
                  >
                    {activeConfirmAction.discardLabel}
                  </button>
                ) : (
                  <UiTooltip text="Cancelar" side="top" align="center">
                    <button
                      key="btn-confirm-discard-icon"
                      type="button"
                      onClick={handleCancelConfirm}
                      className="flex size-7 shrink-0 items-center justify-center rounded-full text-slate-400 hover:text-slate-700 dark:hover:text-slate-200 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 cursor-pointer border-none bg-transparent p-0 active:scale-[0.94] transition-transform"
                      aria-label="Cancelar"
                    >
                      <X className="size-3.5" />
                    </button>
                  </UiTooltip>
                )}
              </div>
            ) : currentGroup ? (
              /* Nivel 1+: Vista de Subgrupo de Acciones con flecha invertida esférica */
              <div key={`state-group-${currentGroup.id}`} className="flex items-center gap-2">
                {/* Texto de elementos seleccionados */}
                <span className="text-[13px] font-normal text-slate-800 dark:text-slate-200 whitespace-nowrap">
                  {countLabel}
                </span>

                {/* Botón esférico perfecto de retorno */}
                <UiTooltip text="Volver a acciones" side="top" align="center">
                  <button
                    key="btn-nav-back"
                    type="button"
                    onClick={handleBack}
                    className="flex size-7 shrink-0 items-center justify-center rounded-full text-slate-700 dark:text-slate-200 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 transition-transform active:scale-[0.94] cursor-pointer border-none bg-transparent p-0"
                    aria-label="Volver a acciones"
                  >
                    <ChevronLeft className="size-4 text-slate-600 dark:text-slate-400" />
                  </button>
                </UiTooltip>


                <div className="flex items-center gap-1">
                  {currentActions.map((act) => {
                    const { isDisabled, reason } = getActionDisabledState(act, selectedCount);
                    const buttonEl = (
                      <button
                        key={act.id}
                        type="button"
                        disabled={isDisabled}
                        onClick={() => handleActionClick(act)}
                        className={cn(
                          'inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full text-[12px] font-normal transition-transform active:scale-[0.96] cursor-pointer whitespace-nowrap',
                          getActionVariantClasses(act),
                          isDisabled && 'opacity-40 cursor-not-allowed pointer-events-auto active:scale-100'
                        )}
                      >
                        {act.icon && <span className="shrink-0">{act.icon}</span>}
                        <span>{act.label}</span>
                      </button>
                    );

                    if (reason) {
                      return (
                        <UiTooltip key={act.id} text={reason} side="top" align="center">
                          {buttonEl}
                        </UiTooltip>
                      );
                    }

                    return buttonEl;
                  })}
                </div>

                {/* Botón esférico perfecto Deseleccionar Todos (X) */}
                <UiTooltip text="Deseleccionar todos" side="top" align="center">
                  <button
                    key="btn-clear-selection-group"
                    type="button"
                    onClick={clearSelection}
                    className="flex size-7 shrink-0 items-center justify-center rounded-full text-slate-400 hover:text-slate-700 dark:hover:text-slate-200 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 cursor-pointer border-none bg-transparent p-0 active:scale-[0.94] transition-transform"
                    aria-label="Deseleccionar todos"
                  >
                    <X className="size-3.5" />
                  </button>
                </UiTooltip>
              </div>
            ) : (
              /* Nivel 0 (Root): [ 1 seleccionado ] | [ 📄 Exportar ] [ ⌘ Acciones ] [ ✕ ] */
              <div key="state-root" className="flex items-center gap-2">
                {/* Texto de elementos seleccionados */}
                <span className="text-[13px] font-normal text-slate-800 dark:text-slate-200 whitespace-nowrap">
                  {countLabel}
                </span>



                {/* Botones de Nivel 0 */}
                {currentActions.length > 0 && (
                  <div className="flex items-center gap-1">
                    {collapseActionsToCommand ? (
                      <button
                        key="btn-open-actions-command"
                        type="button"
                        onClick={() => setIsCommandOpen(true)}
                        className={cn(
                          'inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full px-3 text-sm font-medium',
                          '!border !border-soft bg-white  hover:bg-[var(--background-muted)]  shadow-xs'
                        )}
                        style={{ border: '1px solid var(--border-color)' }}
                        aria-label={`${actionsButtonLabel} (${currentActions.length})`}
                        title="Abrir menú de acciones (⌘K)"
                      >
                        <CommandIcon className="size-3.5 text-slate-600 dark:text-slate-400 shrink-0" />
                        <span>{actionsButtonLabel}</span>
                      </button>
                    ) : (
                      currentActions.map((act) => {
                        const hasChildren = Boolean(act.children && act.children.length > 0);
                        const { isDisabled, reason } = getActionDisabledState(act, selectedCount);

                        const buttonEl = (
                          <button
                            key={act.id}
                            type="button"
                            disabled={isDisabled}
                            onClick={() => handleActionClick(act)}
                            className={cn(
                              'inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full text-[12.5px] transition-transform active:scale-[0.96] cursor-pointer',
                              getActionVariantClasses(act),
                              isDisabled && 'opacity-40 cursor-not-allowed pointer-events-auto active:scale-100'
                            )}
                          >
                            {act.icon ? (
                              <span className="shrink-0">{act.icon}</span>
                            ) : hasChildren ? (
                              <CommandIcon className="size-3.5 text-slate-600 dark:text-slate-400 shrink-0" />
                            ) : null}
                            <span>{act.label}</span>
                            {hasChildren && <ChevronRight className="size-3 text-slate-400 shrink-0" />}
                          </button>
                        );

                        if (reason) {
                          return (
                            <UiTooltip key={act.id} text={reason} side="top" align="center">
                              {buttonEl}
                            </UiTooltip>
                          );
                        }

                        return buttonEl;
                      })
                    )}
                  </div>
                )}

                {/* Botón esférico perfecto Deseleccionar Todos (X) */}
                <UiTooltip text="Deseleccionar todos" side="top" align="center">
                  <button
                    key="btn-clear-selection-root"
                    type="button"
                    onClick={clearSelection}
                    className="flex size-7 shrink-0 items-center justify-center rounded-full text-slate-400 hover:text-slate-700 dark:hover:text-slate-200 hover:bg-[var(--background-muted)] dark:hover:bg-zinc-800 cursor-pointer border-none bg-transparent p-0 active:scale-[0.94] transition-transform"
                    aria-label="Deseleccionar todos"
                  >
                    <X className="size-3.5" />
                  </button>
                </UiTooltip>
              </div>
            )}
          </div>
        </div>
      </FloatingContainer>

      <CommandDialog
        open={isCommandOpen}
        onOpenChange={setIsCommandOpen}
        aria-label="Acciones sobre la selección"
      >
        <Command loop label="Acciones disponibles" filter={filterActionCommand}>
          <CommandInput autoFocus placeholder="Buscar acción..." aria-label="Buscar acción" />
          <CommandList>
            <CommandEmpty>No se encontraron acciones.</CommandEmpty>
            {actionGroups.map(([groupTitle, groupItems]) => (
              <CommandGroup key={groupTitle} heading={groupTitle}>
                {groupItems.map((act, index) => {
                  const { isDisabled, reason } = getActionDisabledState(act, selectedCount);
                  const isDanger = act.variant === 'danger' || act.isDanger;
                  const showSeparator = Boolean((act.separator || act.hasSeparator) && index > 0);

                  return (
                    <div key={act.id}>
                      {showSeparator && <CommandSeparator className="my-1" />}
                      <CommandItem
                        value={`${act.label} ${groupTitle} ${act.id}`}
                        disabled={isDisabled}
                        onSelect={() => {
                          if (isDisabled) return;
                          setIsCommandOpen(false);
                          void handleActionClick(act);
                        }}
                        className={cn(
                          'cursor-pointer flex items-center justify-between gap-2 py-2 px-2.5 rounded-md text-sm',
                          isDanger
                            ? 'text-red-600 dark:text-red-400 data-[selected=true]:text-red-700 dark:data-[selected=true]:text-red-300 data-[selected=true]:bg-red-50 dark:data-[selected=true]:bg-red-950/40'
                            : 'text-primary-color data-[selected=true]:bg-zinc-100 dark:data-[selected=true]:bg-zinc-800'
                        )}
                      >
                        <div className="flex items-center gap-2.5 min-w-0 flex-1">
                          {act.icon ? (
                            <span
                              className={cn(
                                'shrink-0 size-4 flex items-center justify-center',
                                isDanger ? 'text-red-600 dark:text-red-400' : 'text-secondary-color'
                              )}
                            >
                              {act.icon}
                            </span>
                          ) : (
                            <CommandIcon className="size-4 shrink-0 text-secondary-color" />
                          )}
                          <span className="truncate font-medium">{act.label}</span>
                        </div>

                        <div className="flex items-center gap-2 shrink-0">
                          {reason && (
                            <span className="text-xs text-secondary-color truncate max-w-[220px]" title={reason}>
                              {reason}
                            </span>
                          )}
                          {act.shortcut && (
                            <CommandShortcut>{act.shortcut}</CommandShortcut>
                          )}
                          {act.children && act.children.length > 0 && (
                            <ChevronRight className="size-3.5 text-secondary-color" />
                          )}
                        </div>
                      </CommandItem>
                    </div>
                  );
                })}
              </CommandGroup>
            ))}
          </CommandList>
        </Command>
      </CommandDialog>
    </>
  );
}
