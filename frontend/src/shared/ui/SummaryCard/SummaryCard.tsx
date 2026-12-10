import Button from '@/components/ui/AxisButton/Button';
import { cn } from '@/lib/utils';
import { ChevronDown, ChevronUp } from 'lucide-react';
import React, { useState } from 'react';

export type SummaryCardItemVariant = 'default' | 'amber' | 'rose' | 'blue' | 'slate';

export interface SummaryCardItem {
  id?: string | number;
  /** Ícono (ReactNode) o texto abreviado como 'P1', 'P2', 'WRK' */
  iconOrAbbreviation?: React.ReactNode;
  /** Título principal del elemento */
  title: React.ReactNode;
  /** Subtítulo, ruta o metadato secundario */
  subtitle?: React.ReactNode;
  /** Variante semántica de color para el badge/ícono */
  variant?: SummaryCardItemVariant;
  /** Acción opcional al hacer click en el elemento */
  onClick?: () => void;
  /** Clases CSS adicionales para la fila */
  className?: string;
}

export interface SummaryCardProps {
  /** Ícono en la cabecera dentro de un contenedor cuadrado redondeado */
  icon?: React.ReactNode;
  /** Título o contador de la cabecera (ej: "4 comentarios", "Métricas de la posición") */
  title: React.ReactNode;
  /** Elemento opcional a la derecha de la cabecera (ej: botón o badge) */
  headerExtra?: React.ReactNode;
  /** Lista de elementos estructurados */
  items?: SummaryCardItem[];
  /** O contenido libre alternativo en lugar de items */
  children?: React.ReactNode;
  /** Máximo de elementos visibles antes de colapsar */
  maxVisibleItems?: number;
  /** Estado inicial de apertura (por defecto false) */
  defaultExpanded?: boolean;
  /** Callback opcional al alternar visibilidad */
  onExpandedChange?: (expanded: boolean) => void;
  /** Texto personalizado para expandir (recibe el número de items ocultos) */
  expandLabel?: (hiddenCount: number) => React.ReactNode;
  /** Texto personalizado para colapsar */
  collapseLabel?: React.ReactNode;
  /** Clases CSS adicionales para la caja */
  className?: string;
  /** Ocultar divisor entre cabecera y lista de elementos */
  hideDivider?: boolean;
}

export function SummaryCard({
  icon,
  title,
  headerExtra,
  items,
  children,
  maxVisibleItems,
  defaultExpanded = false,
  onExpandedChange,
  expandLabel,
  collapseLabel,
  className,
}: SummaryCardProps) {
  const [isExpanded, setIsExpanded] = useState(defaultExpanded);

  const handleToggle = () => {
    const nextState = !isExpanded;
    setIsExpanded(nextState);
    onExpandedChange?.(nextState);
  };

  const hasStructuredItems = Array.isArray(items) && items.length > 0;
  const childArray = !hasStructuredItems && children ? React.Children.toArray(children) : [];

  const totalCount = hasStructuredItems ? items.length : childArray.length;
  const canCollapse = typeof maxVisibleItems === 'number' && maxVisibleItems > 0 && totalCount > maxVisibleItems;
  const hiddenCount = canCollapse ? Math.max(0, totalCount - maxVisibleItems) : 0;

  const visibleItems = hasStructuredItems
    ? (canCollapse && !isExpanded ? items.slice(0, maxVisibleItems) : items)
    : [];

  const visibleChildren = !hasStructuredItems
    ? (canCollapse && !isExpanded ? childArray.slice(0, maxVisibleItems) : childArray)
    : null;

  return (
    <div
      className={cn(
        'rounded-lg  mb-4 border border-soft bg-white overflow-hidden flex flex-col',
        className
      )}
    >
      {/* Encabezado con border inferior y bg slate levemente más claro */}
      <div className="py-2 px-2 border-b border-soft flex items-center justify-between gap-2 selectedItem transition-colors">
        <div className="flex items-center gap-2.5 min-w-0">
          {icon && (
            <Button
              variant='muted'
              className="w-7 h-7 rounded-lg  text-secondary-color shrink-0 shadow-2xs">
              {icon}
            </Button>
          )}
          <div className="text-sm text-primary-color font-semibold truncate">
            {title}
          </div>
        </div>
        {headerExtra && <div className="shrink-0">{headerExtra}</div>}
      </div>

      {/* Cuerpo de contenido / items */}
      <div className="flex flex-col gap-0">
        {hasStructuredItems ? (
          <div className="flex flex-col gap-0">
            {visibleItems.map((item, index) => {

              return (
                <div
                  key={item.id ?? index}
                  onClick={item.onClick}
                  className={cn(
                    'flex items-center gap-3 px-2 py-1.5  selectedItem transition-colors',
                    item.onClick ? 'cursor-pointer' : '',
                    item.className
                  )}
                >
                  {item.iconOrAbbreviation && (
                    <div
                      className={cn(
                        'w-6 h-6 flex items-center justify-center rounded-lg shadow-none border border-soft hover:bg-transparent'
                      )}
                    >
                      {item.iconOrAbbreviation}
                    </div>
                  )}

                  <div className="flex items-baseline gap-2 min-w-0 flex-1 flex-wrap">
                    <span className="text-sm  text-primary-color">
                      {item.title}
                    </span>
                    {item.subtitle && (
                      <span className="text-xs text-secondary-color truncate">
                        {item.subtitle}
                      </span>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        ) : (
          visibleChildren
        )}

        {/* Botón para alternar visibilidad */}
        {canCollapse && (
          <button
            type="button"
            onClick={handleToggle}
            className="flex items-center pt-2  selectedItem  rounded-none py-2 px-2  w-full gap-1.5 text-xs font-normal text-secondary-color hover:text-primary-color transition-colors pt-1 cursor-pointer select-none self-start"
          >
            <span>
              {isExpanded
                ? (collapseLabel ?? 'Mostrar menos')
                : (expandLabel
                  ? expandLabel(hiddenCount)
                  : hiddenCount === 1
                    ? 'Mostrar 1 más'
                    : `Mostrar ${hiddenCount} más`)}
            </span>
            {isExpanded ? (
              <ChevronUp className="w-3.5 h-3.5 shrink-0" />
            ) : (
              <ChevronDown className="w-3.5 h-3.5 shrink-0" />
            )}
          </button>
        )}
      </div>
    </div>
  );
}

export const CollapsibleCard = SummaryCard;
