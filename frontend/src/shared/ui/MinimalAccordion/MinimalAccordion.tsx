import React, { useState } from 'react';
import { cn } from '@/lib/utils';

export interface MinimalAccordionSectionProps {
  /** Título de la sección */
  title: React.ReactNode;
  /** Icono opcional al inicio del título */
  icon?: React.ReactNode;
  /** Estado abierto por defecto */
  defaultOpen?: boolean;
  /** Estado abierto controlado */
  isOpen?: boolean;
  /** Callback al cambiar el estado */
  onToggle?: (isOpen: boolean) => void;
  /** Acción o elemento accesorio a la derecha (ej: botón o badge) */
  action?: React.ReactNode;
  /** Separador superior sutil (estilo Linear) */
  hasDivider?: boolean;
  /** Contenido interno */
  children: React.ReactNode;
  /** Clases adicionales para el contenedor */
  className?: string;
}

/**
 * Componente acordeón minimalista estilo Linear / Apple:
 * - Sin contenedores con bordes pesados ni tarjetas con padding artificial.
 * - Flecha de navegación tipo sidebar al lado del título (rotación 90deg al abrir).
 * - Sin efectos hover de fondo agresivos.
 */
export const MinimalAccordionSection: React.FC<MinimalAccordionSectionProps> = ({
  title,
  icon,
  defaultOpen = false,
  isOpen: controlledIsOpen,
  onToggle,
  action,
  hasDivider = false,
  children,
  className,
}) => {
  const [internalOpen, setInternalOpen] = useState(defaultOpen);
  const isOpen = controlledIsOpen !== undefined ? controlledIsOpen : internalOpen;

  const handleToggle = () => {
    const nextState = !isOpen;
    if (controlledIsOpen === undefined) {
      setInternalOpen(nextState);
    }
    onToggle?.(nextState);
  };

  return (
    <div className={cn(hasDivider && '', className)}>
      <div className="flex items-center justify-between mb-0">
        <button
          type="button"
          onClick={handleToggle}
          className="flex items-center  px-0 gap-1.5 text-sm font-semibold text-primary-color select-none cursor-pointer"
          aria-expanded={isOpen}
        >
          {icon && <span className="text-secondary-color shrink-0 [&>svg]:size-4">{icon}</span>}
          <span>{title}</span>
          <span
            className={cn(
              'sidebarTriangle shrink-0 text-placeholder-color select-none inline-block transition-transform duration-150 ease-out',
              isOpen ? 'rotate-90 text-secondary-color' : 'rotate-0'
            )}
            style={{ fontSize: 13, lineHeight: 1 }}
            aria-hidden="true"
          >
            ▸
          </span>
        </button>

        {action && <div className="shrink-0">{action}</div>}
      </div>

      {isOpen && <div className="space-y-0.5">{children}</div>}
    </div>
  );
};

export interface LinearPropertyRowProps {
  /** Etiqueta de la propiedad (columna izquierda) */
  label: string;
  /** Icono representativo de la propiedad (se muestra al inicio del label) */
  icon?: React.ReactNode;
  /** Valor de la propiedad (columna derecha) */
  children: React.ReactNode;
  /** Alineación vertical al inicio para textos largos */
  alignTop?: boolean;
  /** Clases adicionales */
  className?: string;
}

/**
 * Fila de propiedad en dos columnas estilo Linear / Apple:
 * Columna izquierda para icono + etiqueta (text-sm), columna derecha para el valor (text-sm).
 */
export const LinearPropertyRow: React.FC<LinearPropertyRowProps> = ({
  label,
  icon,
  children,
  alignTop = false,
  className,
}) => {
  return (
    <div
      className={cn(
        'grid grid-cols-[165px_minmax(0,1fr)] sm:grid-cols-[175px_minmax(0,1fr)] gap-3.5 py-1.5 min-h-[30px] text-sm',
        alignTop ? 'items-start' : 'items-center',
        className
      )}
    >
      <div className="min-w-0 flex items-center gap-2 pt-0.5 text-secondary-color">
        {icon && <span className="shrink-0 text-secondary-color [&>svg]:size-4">{icon}</span>}
        <span className="font-medium truncate select-none inline-block">
          {label}
        </span>
      </div>
      <div
        className={cn(
          'flex items-center min-w-0 text-primary-color font-medium break-words [overflow-wrap:anywhere] text-sm',
          alignTop ? 'pt-0.5 items-start' : 'items-center'
        )}
      >
        <div className="min-w-0 w-full break-words [overflow-wrap:anywhere] flex flex-wrap items-center gap-1.5 [&>*]:min-w-0">{children}</div>
      </div>
    </div>
  );
};
