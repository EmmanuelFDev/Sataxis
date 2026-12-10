import React, { useState } from 'react';
import { cn } from '@/lib/utils';
import { UiTooltip } from '@/components/tooltip/tooltip';

export interface LabelAccordionProps {
  /** Título del acordeón tipo label */
  title: string;
  /** Icono opcional al inicio */
  icon?: React.ReactNode;
  /** Estado abierto por defecto */
  defaultOpen?: boolean;
  /** Permite expandir o contraer la sección. En false conserva el contenido abierto y oculta el indicador. */
  collapsible?: boolean;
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
  /** Clases adicionales para el contenedor del contenido cuando está abierto */
  contentClassName?: string;
}

/**
 * Componente LabelAccordion estilo Linear / Apple:
 * - Sin aspecto de botón, sin bordes ni padding artificial.
 * - Actúa visualmente como un Label interactivo con flecha minimalista pegada al texto.
 * - Triángulo tipo sidebar: rota con fluidez entre '▸' (cerrado) y '▾' (abierto).
 */
export const LabelAccordion: React.FC<LabelAccordionProps> = ({
  title,
  icon,
  defaultOpen = true,
  collapsible = true,
  isOpen: controlledIsOpen,
  onToggle,
  action,
  hasDivider = false,
  children,
  className,
  contentClassName,
}) => {
  const [internalOpen, setInternalOpen] = useState(defaultOpen);
  const isOpen = !collapsible || (controlledIsOpen !== undefined ? controlledIsOpen : internalOpen);

  const handleToggle = () => {
    if (!collapsible) return;
    const nextState = !isOpen;
    if (controlledIsOpen === undefined) {
      setInternalOpen(nextState);
    }
    onToggle?.(nextState);
  };

  const headingContent = <>
    {icon && <span className="text-secondary-color shrink-0 [&>svg]:size-4">{icon}</span>}
    <span>{title}</span>
    {collapsible && <span
      className={cn(
        'sidebarTriangle shrink-0 text-placeholder-color select-none inline-block transition-transform duration-150 ease-out',
        isOpen ? 'rotate-90 text-secondary-color' : 'rotate-0'
      )}
      style={{ fontSize: 13, lineHeight: 1 }}
      aria-hidden="true"
    >
      ▸
    </span>}
  </>;

  const headingClassName = "inline-flex items-center gap-1.5 p-0 m-0 border-0 bg-transparent text-sm font-semibold text-primary-color select-none";

  return (
    <div className={cn(hasDivider && '', className)}>
      <div className="flex items-center justify-between mb-2 pb-0 shrink-0">
        {collapsible ? <button
          type="button"
          onClick={handleToggle}
          className={cn(headingClassName, "cursor-pointer focus:outline-none")}
          aria-expanded={isOpen}
        >{headingContent}</button> : <div className={headingClassName}>{headingContent}</div>}

        {action && <div className="shrink-0">{action}</div>}
      </div>

      {isOpen && <div className={cn('space-y-0.5', contentClassName)}>{children}</div>}
    </div>
  );
};

export interface LinearPropertyRowProps {
  /** Etiqueta de la propiedad (columna izquierda) */
  label: string;
  /** Ayuda explicativa o tooltip que describe el campo */
  tooltip?: string;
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
  tooltip,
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
        {tooltip ? (
          <UiTooltip
            text={tooltip}
            side="top"
            align="start"
            triggerClassName="min-w-0 flex-1"
          >
            <span className="block min-w-0 w-full truncate select-none font-medium">
              {label}
            </span>
          </UiTooltip>
        ) : (
          <span className="block min-w-0 w-full truncate select-none font-medium">
            {label}
          </span>
        )}
      </div>
      <div
        className={cn(
          'min-w-0 text-primary-color font-normal break-words [overflow-wrap:anywhere] text-sm',
          alignTop ? 'pt-0.5 flex items-start' : 'flex items-center'
        )}
      >
        <div className={cn('min-w-0 w-full break-words [overflow-wrap:anywhere]', alignTop ? 'block' : 'flex flex-wrap items-center gap-1.5 [&>*]:min-w-0')}>
          {children}
        </div>
      </div>
    </div>
  );
};
