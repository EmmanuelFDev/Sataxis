import { cn } from '@/lib/utils';
import { Check, ChevronDown } from 'lucide-react';
import { useState, type ReactNode } from 'react';

export interface AccordionProps {
  /** Título principal del acordeón */
  title: string;
  /** Subtítulo o descripción secundaria */
  description?: string;
  /** Número o identificador visual opcional (ej: 1, 2, 3...) */
  number?: number | string;
  /** Icono personalizado alternativo al número (o complementario si hay número) */
  icon?: ReactNode;
  /** Badge o contenido de estado adicional (se ubica al extremo derecho antes del chevron) */
  badge?: ReactNode;
  /** Si está marcado como completado */
  completed?: boolean;
  /** Si es el elemento activo / destacado */
  active?: boolean;
  /** Si es opcional */
  optional?: boolean;
  /** Ocultar el círculo numérico explícitamente */
  hideNumber?: boolean;
  /** Estado abierto controlado (opcional) */
  isOpen?: boolean;
  /** Estado abierto por defecto (por defecto true) */
  defaultOpen?: boolean;
  /** Callback al expandir o colapsar */
  onToggle?: (isOpen: boolean) => void;
  /** Habilitar colapso interactivo (por defecto true) */
  collapsible?: boolean;
  /** ID del elemento en el DOM */
  id?: string;
  /** Contenido interno */
  children: ReactNode;
  /** Clases CSS adicionales */
  className?: string;
}

/**
 * Componente Accordion empresarial y reutilizable del sistema de diseño:
 * Permite presentar secciones colapsables con título, icono, subtítulo, badges alineados a la derecha,
 * número/icono opcional centrado y cuerpo animado sin flicker.
 */
export function Accordion({
  title,
  description,
  number,
  icon,
  badge,
  completed = false,
  active = false,
  optional = false,
  hideNumber = false,
  isOpen: controlledIsOpen,
  defaultOpen = false,
  onToggle,
  collapsible = true,
  id,
  children,
  className,
}: AccordionProps) {
  const isControlled = controlledIsOpen !== undefined;
  const [internalIsOpen, setInternalIsOpen] = useState(defaultOpen);
  const isOpen = isControlled ? controlledIsOpen : internalIsOpen;

  const showCircle = !hideNumber && (number !== undefined || (icon !== undefined && number === undefined) || completed);

  const handleHeaderClick = () => {
    if (!collapsible) return;
    const nextState = !isOpen;
    if (!isControlled) {
      setInternalIsOpen(nextState);
    }
    onToggle?.(nextState);
  };

  return (
    <div
      id={id}
      className={cn(
        'rounded-xl border border-soft bg-transparent overflow-hidden shadow-xs scroll-mt-4',
        active && 'dark:ring-zinc-100/20 shadow-sm',
        className
      )}
    >
      {/* Cabecera del Acordeón */}
      <div
        onClick={handleHeaderClick}
        role={collapsible ? 'button' : undefined}
        tabIndex={collapsible ? 0 : undefined}
        aria-expanded={collapsible ? isOpen : undefined}
        onKeyDown={(event) => {
          if (event.target === event.currentTarget && collapsible && (event.key === 'Enter' || event.key === ' ')) {
            event.preventDefault();
            handleHeaderClick();
          }
        }}
        className={cn(
          'flex items-center border-b justify-between p-3.5 select-none transition-colors bg-transparent',
          collapsible && 'cursor-pointer hover:bg-muted/30',
          !isOpen ? 'border-transparent' : 'border-soft'
        )}
      >
        {/* Lado Izquierdo: Círculo Numérico + Icono + Título y Subtítulo */}
        <div className="flex items-center gap-3 min-w-0 flex-1 pr-3">
          {showCircle && (
            <div
              className={cn(
                'size-7 rounded-full flex items-center justify-center font-bold text-xs shrink-0 select-none text-center',
                completed &&
                'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900',
                active &&
                'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 ring-4 ring-zinc-200 dark:ring-zinc-800',
                !completed &&
                !active &&
                (number !== undefined
                  ? 'bg-muted/40 text-zinc-700 dark:text-zinc-300 border border-soft'
                  : 'bg-transparent text-secondary-color')
              )}
            >
              {completed ? (
                <Check className="size-3.5 stroke-[2.5] text-white dark:text-zinc-900 shrink-0" />
              ) : (
                <span className="inline-flex items-center justify-center leading-none text-center select-none translate-y-[0.5px] tabular-nums">
                  {icon ?? number}
                </span>
              )}
            </div>
          )}

          <div className="flex flex-col min-w-0 truncate gap-0.5">
            <h3 className="text-xs font-bold text-primary-color leading-tight truncate m-0">
              {title}
            </h3>
            {description && (
              <span className="text-[11px] text-secondary-color leading-tight truncate">
                {description}
              </span>
            )}
          </div>
        </div>

        {/* Lado Derecho: Badge de Estado / Píldora Slate + Chevron */}
        <div className="flex items-center gap-2.5 shrink-0">
          {badge}
          {optional && (
            <span className="text-[10px] text-zinc-400 font-normal select-none">(Opcional)</span>
          )}

          {collapsible && (
            <div className="p-1 rounded text-secondary-color hover:text-primary-color">
              <ChevronDown
                className={cn(
                  'size-4 transition-transform duration-200',
                  isOpen ? 'rotate-0' : '-rotate-90'
                )}
              />
            </div>
          )}
        </div>
      </div>

      {/* Cuerpo del Acordeón */}
      {isOpen && (
        <div className="p-4 flex flex-col gap-3 animate-in fade-in-0 duration-150">
          {children}
        </div>
      )}
    </div>
  );
}
