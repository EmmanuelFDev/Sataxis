import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { DropdownListTitle } from '@/components/ui/DropdownListLayout';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import { cn } from '@/lib/utils';

export interface TableListPopoverProps {
  trigger: ReactNode;
  children: ReactNode;
  /** Título opcional fijo en la cabecera del listado desplegable. */
  title?: ReactNode;
  ariaLabel: string;
  open?: boolean;
  onOpenChange?: (open: boolean) => void;
  /** Modo de apertura: 'click' (por defecto, ej. Tareas pendientes) o 'hover' (ej. cambios de auditoría). */
  triggerMode?: 'click' | 'hover';
  hoverDelayMs?: number;
  align?: 'start' | 'center' | 'end';
  sideOffset?: number;
  contentClassName?: string;
  bodyClassName?: string;
}

/**
 * Popover de listado canónico para celdas de tabla (ej. Tareas pendientes, cambios de auditoría).
 * Mantiene alto máximo acotado (`max-h-80`), scroll interno y título opcional fijo.
 */
export function TableListPopover({
  trigger,
  children,
  title,
  ariaLabel,
  open: controlledOpen,
  onOpenChange,
  triggerMode = 'click',
  hoverDelayMs = 140,
  align = 'start',
  sideOffset = 4,
  contentClassName,
  bodyClassName,
}: TableListPopoverProps) {
  const [uncontrolledOpen, setUncontrolledOpen] = useState(false);
  const openTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const closeTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  const isHover = triggerMode === 'hover';
  const isControlled = controlledOpen !== undefined;
  const effectiveOpen = isControlled ? controlledOpen : uncontrolledOpen;

  const setOpen = useCallback((next: boolean) => {
    if (!isControlled) setUncontrolledOpen(next);
    onOpenChange?.(next);
  }, [isControlled, onOpenChange]);

  const clearTimers = useCallback(() => {
    if (openTimerRef.current) {
      clearTimeout(openTimerRef.current);
      openTimerRef.current = null;
    }
    if (closeTimerRef.current) {
      clearTimeout(closeTimerRef.current);
      closeTimerRef.current = null;
    }
  }, []);

  useEffect(() => clearTimers, [clearTimers]);

  const scheduleOpen = useCallback(() => {
    if (!isHover) return;
    if (closeTimerRef.current) {
      clearTimeout(closeTimerRef.current);
      closeTimerRef.current = null;
    }
    if (effectiveOpen) return;
    if (openTimerRef.current) clearTimeout(openTimerRef.current);
    openTimerRef.current = setTimeout(() => {
      openTimerRef.current = null;
      setOpen(true);
    }, hoverDelayMs);
  }, [effectiveOpen, hoverDelayMs, isHover, setOpen]);

  const scheduleClose = useCallback(() => {
    if (!isHover) return;
    if (openTimerRef.current) {
      clearTimeout(openTimerRef.current);
      openTimerRef.current = null;
    }
    if (closeTimerRef.current) clearTimeout(closeTimerRef.current);
    closeTimerRef.current = setTimeout(() => {
      closeTimerRef.current = null;
      setOpen(false);
    }, 160);
  }, [isHover, setOpen]);

  const cancelClose = useCallback(() => {
    if (!isHover) return;
    if (closeTimerRef.current) {
      clearTimeout(closeTimerRef.current);
      closeTimerRef.current = null;
    }
  }, [isHover]);

  return (
    <DropdownMenu
      open={isControlled || isHover ? effectiveOpen : undefined}
      onOpenChange={next => {
        clearTimers();
        setOpen(next);
      }}
      modal={!isHover}
    >
      {isHover ? (
        <DropdownMenuTrigger asChild>
          <div
            className="flex w-full min-w-0 items-center"
            onMouseEnter={scheduleOpen}
            onMouseLeave={scheduleClose}
          >
            {trigger}
          </div>
        </DropdownMenuTrigger>
      ) : (
        <DropdownMenuTrigger asChild>{trigger}</DropdownMenuTrigger>
      )}
      <DropdownMenuContent
        align={align}
        sideOffset={sideOffset}
        aria-label={ariaLabel}
        aria-labelledby={undefined}
        className={cn(
          'max-h-80 w-max max-w-[calc(100vw-2rem)] overflow-y-auto overscroll-contain sataxis-custom-scrollbar',
          title && 'p-0',
          contentClassName,
        )}
        onClick={event => event.stopPropagation()}
        onMouseEnter={isHover ? cancelClose : undefined}
        onMouseLeave={isHover ? scheduleClose : undefined}
        onCloseAutoFocus={isHover ? event => event.preventDefault() : undefined}
      >
        {title && (
          typeof title === 'string'
            ? <DropdownListTitle title={title} className="sticky top-0 z-10 bg-popover" />
            : (
              <div className="sticky top-0 z-10 border-b border-soft bg-popover px-3 py-2 text-xs font-semibold text-secondary-color">
                {title}
              </div>
            )
        )}
        {title
          ? <div className={cn('p-1', bodyClassName)}>{children}</div>
          : children}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
