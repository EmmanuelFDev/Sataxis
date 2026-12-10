import { UiTooltip } from '@/components/tooltip/tooltip';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuPortal,
  DropdownMenuSeparator,
  DropdownMenuSub,
  DropdownMenuSubContent,
  DropdownMenuSubTrigger,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import { sataxisConfirm } from '@/features/dialogs/SataxisDialogs';
import { cn } from '@/lib/utils';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { Check, Loader2, Search, SlidersHorizontal, X } from 'lucide-react';
import React, { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTableSelection } from '../TableSelection/TableSelectionContext';
import { getActionDisabledState } from '../TableSelection/selectionActionUtils';

export interface ActionContextMenuProps<T = any> {
  /** Acciones disponibles a renderizar */
  actions?:
  | SelectionActionOption[]
  | ((context: {
    selectedIds: (string | number)[];
    selectedItems: T[];
    clearSelection: () => void;
  }) => SelectionActionOption[]);
  /** IDs seleccionados (opcional, se infiere del contexto si no se pasa) */
  selectedIds?: (string | number)[];
  /** Elementos seleccionados (opcional, se infiere del contexto si no se pasa) */
  selectedItems?: T[];
  /** Cantidad de elementos seleccionados (opcional, se infiere del contexto si no se pasa) */
  selectedCount?: number;
  /** Callback para limpiar la selección */
  onClearSelection?: () => void;
  /** Disparador visual personalizado (por defecto renderiza botón de tres puntos `•••`) */
  trigger?: ReactNode;
  /** Ícono personalizado para el botón disparador (por defecto SlidersHorizontal) */
  icon?: ReactNode;
  /** Título accesible del disparador */
  title?: string;
  /** Clases CSS adicionales para el botón disparador */
  className?: string;
  /** Posición de alineación del menú desplegable */
  align?: 'start' | 'center' | 'end';
  /** Lado preferido de apertura. Radix puede invertirlo si no hay espacio disponible. */
  side?: 'top' | 'right' | 'bottom' | 'left';
  /** Si debe mostrarse únicamente cuando hay elementos seleccionados */
  showOnlyWhenSelected?: boolean;
  /**
   * Muestra el resumen de selección y la acción para deseleccionar.
   * Es opt-in: un menú contextual es, por defecto, solo un contenedor de acciones.
   */
  showSelectionHeader?: boolean;
  /** Mantiene visible el disparador aunque no haya acciones resueltas. */
  showWhenEmpty?: boolean;
  /** Mensaje mostrado cuando no hay acciones disponibles. */
  emptyMessage?: ReactNode;
  /** Modo de confirmación por defecto: 'inline' (dentro del menú) o 'dialog' (cuadro modal del sistema) */
  confirmationMode?: 'inline' | 'dialog';
}

function filterActionOptions(
  list: SelectionActionOption[],
  query: string,
  selectedCount: number
): SelectionActionOption[] {
  const q = normalizeSearchText(query);
  const result: SelectionActionOption[] = [];

  for (const item of list) {
    if (item.isSeparator) continue;

    const min = item.minSelections !== undefined ? item.minSelections : 1;
    if (selectedCount < min) {
      continue;
    }
    if (typeof item.maxSelections === 'number' && selectedCount > item.maxSelections) {
      continue;
    }

    const filteredChildren = item.children
      ? filterActionOptions(item.children, query, selectedCount)
      : undefined;

    if (item.children && (!filteredChildren || filteredChildren.length === 0)) {
      continue;
    }

    if (q) {
      const matchesSelf = normalizeSearchText(item.label).includes(q);
      const matchesChildren = Boolean(filteredChildren && filteredChildren.length > 0);
      if (!matchesSelf && !matchesChildren) continue;
    }

    result.push({
      ...item,
      children: filteredChildren ?? item.children,
    });
  }

  return result;
}

/**
 * Componente agnóstico de menú contextual de acciones (estilo Linear `•••`).
 * Permite ejecutar acciones simples, submenús jerárquicos, confirmaciones inline o por diálogo modal,
 * y filtrado dinámico al escribir mientras el menú está abierto.
 */
export function ActionContextMenu<T = any>({
  actions,
  selectedIds: propSelectedIds,
  selectedItems: propSelectedItems,
  selectedCount: propSelectedCount,
  onClearSelection,
  trigger,
  icon,
  title,
  className = '',
  align = 'start',
  side = 'bottom',
  showOnlyWhenSelected = false,
  showSelectionHeader = false,
  showWhenEmpty = false,
  emptyMessage = 'No se encontraron acciones',
  confirmationMode: defaultConfirmationMode = 'inline',
}: ActionContextMenuProps<T>) {
  // Contexto opcional de tabla (fallback seguro si no se pasan props directas)
  const tableSelection = useTableSelection<T>();

  // Si se pasaron acciones explícitas por props, el menú está habilitado de forma autónoma.
  // Solo se supedita a tableSelection?.enabled cuando depende del contexto de selección de tabla.
  const isEnabled = actions !== undefined ? true : Boolean(tableSelection?.enabled);
  const effectiveSelectedIds = propSelectedIds ?? tableSelection?.selectedIds ?? [];
  const effectiveSelectedItems = propSelectedItems ?? tableSelection?.selectedItems ?? [];
  const effectiveSelectedCount = propSelectedCount ?? tableSelection?.selectedCount ?? effectiveSelectedIds.length;
  const effectiveClearSelection = onClearSelection ?? tableSelection?.clearSelection ?? (() => { });

  const [open, setOpen] = useState(false);
  const [isBusy, setIsBusy] = useState(false);
  const [confirmingAction, setConfirmingAction] = useState<SelectionActionOption | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  const [submenuDirection, setSubmenuDirection] = useState<'ltr' | 'rtl'>(side === 'left' ? 'rtl' : 'ltr');
  const searchInputRef = useRef<HTMLInputElement>(null);
  const menuContentRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) {
      setSearchQuery('');
      setConfirmingAction(null);
    }
  }, [open]);

  const contextParam = useMemo(
    () => ({
      selectedIds: effectiveSelectedIds,
      selectedItems: effectiveSelectedItems,
      clearSelection: effectiveClearSelection,
    }),
    [effectiveSelectedIds, effectiveSelectedItems, effectiveClearSelection]
  );

  const rawActions = useMemo<SelectionActionOption[]>(() => {
    if (!actions) return [];
    if (typeof actions === 'function') {
      return actions(contextParam);
    }
    return actions;
  }, [actions, contextParam]);

  const resolvedActions = useMemo<SelectionActionOption[]>(() => {
    return filterActionOptions(rawActions, searchQuery, effectiveSelectedCount);
  }, [rawActions, searchQuery, effectiveSelectedCount]);

  const handleKeyDown = useCallback(
    (e: React.KeyboardEvent<HTMLDivElement>) => {
      // Si ya está enfocado en el input de búsqueda
      if (document.activeElement === searchInputRef.current) {
        return;
      }

      // Si se presiona una tecla de texto alfanumérica para iniciar búsqueda
      if (
        e.key.length === 1 &&
        !e.ctrlKey &&
        !e.metaKey &&
        !e.altKey
      ) {
        e.preventDefault();
        e.stopPropagation();
        setSearchQuery((prev) => prev + e.key);
      }
    },
    []
  );

  useEffect(() => {
    if (searchQuery !== '') {
      searchInputRef.current?.focus();
    }
  }, [searchQuery]);

  useEffect(() => {
    if (!open) return;

    const frame = window.requestAnimationFrame(() => {
      const content = menuContentRef.current;
      if (!content) return;

      const bounds = content.getBoundingClientRect();
      const availableOnLeft = bounds.left;
      const availableOnRight = window.innerWidth - bounds.right;
      const requiredSubmenuWidth = 224;
      setSubmenuDirection(
        availableOnRight >= requiredSubmenuWidth || availableOnLeft < requiredSubmenuWidth
          ? 'ltr'
          : 'rtl',
      );
    });

    return () => window.cancelAnimationFrame(frame);
  }, [open, side]);

  const handleExecute = useCallback(
    async (act: SelectionActionOption) => {
      const { isDisabled } = getActionDisabledState(act, effectiveSelectedCount);
      if (isDisabled) return;

      if (act.requiresConfirmation) {
        const mode = act.confirmationMode ?? defaultConfirmationMode;
        if (mode === 'dialog') {
          setOpen(false);
          const message = typeof act.confirmationMessage === 'string'
            ? act.confirmationMessage
            : `¿Confirmas ${act.label.toLowerCase()}?`;
          const title = act.confirmationTitle ?? (act.isDanger || act.variant === 'danger' ? 'Confirmar eliminación' : 'Confirmar operación');
          const confirmLabel = typeof act.confirmLabel === 'string' ? act.confirmLabel : 'Confirmar';
          const cancelLabel = typeof act.discardLabel === 'string' ? act.discardLabel : 'Cancelar';
          const tone = (act.variant === 'danger' || act.isDanger) ? 'danger' : 'primary';

          const confirmed = await sataxisConfirm(message, {
            title,
            confirmLabel,
            cancelLabel,
            tone,
          });

          if (confirmed) {
            try {
              setIsBusy(true);
              if (act.onConfirm) {
                await act.onConfirm();
              } else if (act.onClick) {
                await act.onClick();
              }
            } finally {
              setIsBusy(false);
            }
          } else {
            act.onDiscard?.();
          }
          return;
        }

        setConfirmingAction(act);
        return;
      }

      try {
        setIsBusy(true);
        if (act.onClick) {
          await act.onClick();
        } else if (act.onConfirm) {
          await act.onConfirm();
        }
        setOpen(false);
      } finally {
        setIsBusy(false);
      }
    },
    [effectiveSelectedCount, defaultConfirmationMode]
  );

  const handleConfirmAction = useCallback(async () => {
    if (!confirmingAction) return;
    try {
      setIsBusy(true);
      if (confirmingAction.onConfirm) {
        await confirmingAction.onConfirm();
      } else if (confirmingAction.onClick) {
        await confirmingAction.onClick();
      }
      setConfirmingAction(null);
      setOpen(false);
    } finally {
      setIsBusy(false);
    }
  }, [confirmingAction]);

  if (!isEnabled || (rawActions.length === 0 && !showWhenEmpty)) return null;
  if (showOnlyWhenSelected && effectiveSelectedCount === 0) return null;

  const isSearching = searchQuery.trim().length > 0;

  const renderActionItem = (act: SelectionActionOption, index: number = 0) => {
    if (act.isSeparator) {
      if (index === 0 || isSearching) return null;
      return (
        <DropdownMenuSeparator
          key={act.id}
          className="my-1 h-px bg-[var(--border-soft,#e2e8f0)] -mx-1"
        />
      );
    }

    const hasChildren = Boolean(act.children && act.children.length > 0);
    const { isDisabled, reason } = getActionDisabledState(act, effectiveSelectedCount);
    const isDanger = act.variant === 'danger' || act.isDanger;
    const shouldPrependSeparator = index > 0 && !isSearching && Boolean(act.separator || act.hasSeparator);
    const shouldShowSectionTitle = !isSearching && Boolean(act.sectionTitle);

    const node = hasChildren ? (
      <DropdownMenuSub key={act.id}>
        <DropdownMenuSubTrigger
          disabled={isDisabled}
          className={cn(
            'flex items-center gap-2 px-2.5 py-1.5 text-xs font-medium rounded-md transition-colors cursor-pointer select-none min-h-[30px] w-full text-primary-color hover:bg-[var(--background-muted)] focus:bg-[var(--background-muted)] group',
            isDisabled && 'opacity-40 cursor-not-allowed'
          )}
        >
          {act.icon && (
            <span className="size-3.5 shrink-0 inline-flex items-center justify-center [&_svg]:size-3.5 [&_svg]:shrink-0 [&_svg]:block">
              {act.icon}
            </span>
          )}
          <span className="flex-1 truncate leading-tight text-left">{act.label}</span>
          {(act.shortcut || act.secondaryText) && (
            <span className="ml-auto pl-2 inline-flex items-center gap-1.5 text-secondary-color select-none shrink-0">
              {act.shortcut && <span className="text-[10px] font-mono tracking-wider opacity-70">{act.shortcut}</span>}
              {act.secondaryText && <span className="text-xs font-normal normal-case tracking-normal">{act.secondaryText}</span>}
            </span>
          )}
        </DropdownMenuSubTrigger>
        <DropdownMenuPortal>
          <DropdownMenuSubContent
            style={{ direction: 'ltr' }}
            className="min-w-[180px] p-1 bg-white border border-soft rounded-lg shadow-lg z-[99999]"
          >
            <div className="flex flex-col gap-0.5">
              {act.children!.map((child, childIdx) => renderActionItem(child, childIdx))}
            </div>
          </DropdownMenuSubContent>
        </DropdownMenuPortal>
      </DropdownMenuSub>
    ) : (
      <DropdownMenuItem
        key={act.id}
        disabled={isDisabled || isBusy}
        onSelect={(e) => {
          if (isDisabled || isBusy) {
            e.preventDefault();
            return;
          }
          if (act.requiresConfirmation) {
            e.preventDefault();
            void handleExecute(act);
            return;
          }
          void handleExecute(act);
        }}
        className={cn(
          'flex items-center gap-2 px-2.5 py-1.5 text-xs font-medium rounded-md transition-colors cursor-pointer select-none min-h-[30px] w-full group',
          isDanger
            ? 'text-red-600 dark:text-red-400 hover:bg-red-50 dark:hover:bg-red-950/50 focus:bg-red-50 dark:focus:bg-red-950/50 focus:text-red-600'
            : 'text-primary-color hover:bg-[var(--background-muted)] focus:bg-[var(--background-muted)]',
          isDisabled && 'opacity-40 cursor-not-allowed hover:bg-transparent focus:bg-transparent'
        )}
      >
        {act.icon && (
          <span className="size-3.5 shrink-0 inline-flex items-center justify-center [&_svg]:size-3.5 [&_svg]:shrink-0 [&_svg]:block">
            {act.icon}
          </span>
        )}
        <span className="flex-1 truncate leading-tight text-left">{act.label}</span>
        {(act.shortcut || act.secondaryText) && (
          <span className="ml-auto pl-2 inline-flex items-center gap-1.5 text-[10px] text-secondary-color select-none opacity-70 group-hover:text-primary-color shrink-0">
            {act.shortcut && <span className="font-mono tracking-wider">{act.shortcut}</span>}
            {act.secondaryText && <span className="font-medium normal-case tracking-normal">{act.secondaryText}</span>}
          </span>
        )}
        {act.selected && (
          <Check className={cn('size-3.5 shrink-0 text-blue-600', !(act.shortcut || act.secondaryText) && 'ml-auto')} />
        )}
      </DropdownMenuItem>
    );

    const wrappedNode = reason && isDisabled ? (
      <UiTooltip key={act.id} text={reason} side="right" align="center" sideOffset={6} triggerClassName="w-full block">
        <div>{node}</div>
      </UiTooltip>
    ) : node;

    if (shouldPrependSeparator || shouldShowSectionTitle) {
      return (
        <React.Fragment key={`section-wrapper-${act.id}`}>
          {shouldPrependSeparator && (
            <DropdownMenuSeparator className="my-1 h-px bg-[var(--border-soft,#e2e8f0)] -mx-1" />
          )}
          {shouldShowSectionTitle && (
            <div className="px-2.5 pt-1.5 pb-0.5 text-[10px] font-semibold text-secondary-color uppercase tracking-wider select-none">
              {act.sectionTitle}
            </div>
          )}
          {wrappedNode}
        </React.Fragment>
      );
    }

    return wrappedNode;
  };

  return (
    <DropdownMenu modal={false} open={open} onOpenChange={setOpen} dir={submenuDirection}>
      <DropdownMenuTrigger asChild>
        {trigger ? (
          <div>{trigger}</div>
        ) : (
          <div>
            <UiTooltip
              text={title || (showSelectionHeader && effectiveSelectedCount > 0
                ? `${effectiveSelectedCount} ${effectiveSelectedCount === 1 ? 'seleccionado' : 'seleccionados'}`
                : 'Acciones')}
              side="bottom"
              align="end"
              disabled={open}
              suppressAfterClick
            >
              <button
                type="button"
                aria-label={title || 'Acciones de contexto'}
                className={cn(
                  'size-7 p-0 flex items-center justify-center rounded-lg text-secondary-color hover:text-primary-color hover:bg-[var(--background-muted)] transition-colors border-none bg-transparent cursor-pointer relative shrink-0 outline-none focus:outline-none focus:ring-0 focus-visible:outline-none select-none leading-none',
                  open && 'bg-[var(--background-muted,#f1f5f9)] text-primary-color font-medium',
                  className
                )}
              >
                {isBusy ? (
                  <Loader2 className="size-4 animate-spin text-primary-color shrink-0" />
                ) : (
                  icon ?? <SlidersHorizontal className="size-4 shrink-0 block" />
                )}
              </button>
            </UiTooltip>
          </div>
        )}
      </DropdownMenuTrigger>

      <DropdownMenuContent
        ref={menuContentRef}
        style={{ direction: 'ltr' }}
        align={align}
        side={side}
        sideOffset={2}
        onKeyDownCapture={handleKeyDown}
        className="w-56 p-0 bg-white border border-soft rounded-lg shadow-lg z-[99999] animate-in fade-in-0 zoom-in-95 duration-100 overflow-hidden"
      >
        {confirmingAction ? (
          /* Estado de confirmación inline dentro del menú */
          <div className="p-2.5 flex flex-col gap-2">
            <p className="text-xs text-primary-color font-medium leading-snug">
              {confirmingAction.confirmationMessage || `¿Confirmas ${confirmingAction.label.toLowerCase()}?`}
            </p>
            <div className="flex items-center justify-end gap-1.5 pt-1.5">
              <button
                type="button"
                onClick={() => setConfirmingAction(null)}
                className="h-7 px-2.5 text-xs font-medium text-secondary-color hover:text-primary-color bg-transparent hover:bg-[var(--background-muted,#f1f5f9)] rounded-md transition-colors border border-soft cursor-pointer flex items-center justify-center select-none"
              >
                {confirmingAction.discardLabel || 'Cancelar'}
              </button>
              <button
                type="button"
                onClick={handleConfirmAction}
                className={cn(
                  'h-7 px-2.5 text-xs font-medium rounded-md transition-colors cursor-pointer border flex items-center justify-center gap-1 shadow-sm select-none',
                  confirmingAction.variant === 'danger' || confirmingAction.isDanger
                    ? 'bg-red-600 hover:bg-red-700 text-white border-red-600'
                    : 'bg-[#18181b] hover:bg-[#27272a] text-white border-[#18181b] dark:bg-zinc-100 dark:text-zinc-900 dark:border-zinc-100'
                )}
              >
                <span>{confirmingAction.confirmLabel || 'Confirmar'}</span>
              </button>
            </div>
          </div>
        ) : (
          <>
            {/* Barra de búsqueda interactiva estilo Linear al tipear */}
            {searchQuery !== '' && (
              <div
                className="h-8 px-2.5 flex items-center gap-2 border-b border-soft bg-[var(--background-muted,#f8fafc)]/50 box-border"
                onClick={(e) => e.stopPropagation()}
                onKeyDown={(e) => e.stopPropagation()}
              >
                <span className="size-3.5 inline-flex items-center justify-center shrink-0">
                  <Search className="size-3.5 text-secondary-color" />
                </span>
                <input
                  ref={searchInputRef}
                  type="text"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  onKeyDown={(e) => {
                    e.stopPropagation();
                    if (e.key === 'Escape') {
                      e.preventDefault();
                      setSearchQuery('');
                    }
                  }}
                  placeholder="Buscar..."
                  className="flex-1 h-full bg-transparent text-xs leading-none text-primary-color outline-none border-none p-0 m-0 placeholder:text-placeholder-color focus:ring-0"
                  autoFocus
                />
                <button
                  type="button"
                  onClick={() => setSearchQuery('')}
                  className="size-4 inline-flex items-center justify-center text-secondary-color hover:text-primary-color p-0 bg-transparent border-none cursor-pointer rounded shrink-0 transition-colors"
                >
                  <X className="size-3.5" />
                </button>
              </div>
            )}

            {showSelectionHeader && effectiveSelectedCount > 0 && searchQuery === '' && (
              <div className="flex items-center justify-between px-3 py-1.5 border-b border-soft text-[11px] text-secondary-color font-medium bg-[var(--background-muted,#f8fafc)]/40">
                <span>{effectiveSelectedCount} {effectiveSelectedCount === 1 ? 'seleccionado' : 'seleccionados'}</span>
                <button
                  type="button"
                  onClick={() => {
                    effectiveClearSelection();
                    setOpen(false);
                  }}
                  className="hover:text-primary-color underline cursor-pointer bg-transparent border-none p-0 text-[11px] font-medium"
                >
                  Deseleccionar
                </button>
              </div>
            )}

            <div className="p-1 flex flex-col gap-0.5 max-h-64 overflow-y-auto">
              {resolvedActions.length > 0 ? (
                resolvedActions.map((act) => renderActionItem(act))
              ) : (
                <div className="py-3 px-2 text-center text-xs text-secondary-color select-none">
                  {emptyMessage}
                </div>
              )}
            </div>
          </>
        )}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
