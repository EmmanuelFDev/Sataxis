import type { ReactNode } from 'react';
import { Check, Plus } from 'lucide-react';
import { cn } from '@/lib/utils';

export interface ChipSelectorItem<T = string> {
  value: T;
  label: ReactNode;
  icon?: ReactNode;
  disabled?: boolean;
}

export interface ChipSelectorProps<T = string> {
  /** Colección de opciones a mostrar como chips interactivos */
  items: ChipSelectorItem<T>[];
  /** Array de valores seleccionados en modo selección múltiple */
  value?: T[];
  /** Callback al pulsar un chip pasando su valor */
  onSelect?: (value: T) => void;
  /** Callback para alternar un valor en selección múltiple */
  onToggle?: (value: T) => void;
  /** Título o encabezado opcional sobre los chips */
  label?: ReactNode;
  /** Variante visual de la etiqueta: 'eyebrow' (estilo sección técnica en mayúsculas) o 'default' */
  labelVariant?: 'eyebrow' | 'default';
  /** Deshabilita la interacción con todos los chips */
  disabled?: boolean;
  /** Icono común para todos los items si el item no define uno propio */
  icon?: ReactNode;
  /** Si debe mostrar iconos automáticos (+ para no seleccionado, ✓ para seleccionado). Por defecto true. */
  showIcons?: boolean;
  /** Tamaño de los chips: 'sm' (por defecto, idéntico a DimensionChainSection) o 'default' */
  size?: 'sm' | 'default';
  /** Clases CSS para el contenedor exterior */
  className?: string;
  /** Clases CSS para la fila/flex de chips */
  chipsClassName?: string;
}

/**
 * ChipSelector: Componente atómico y reusable para botoneras de adición o selección
 * múltiple en forma de chips compactos (días de la semana, dimensiones, filtros, tags).
 * Adopta la estética de DimensionChainSection: bordes suaves, fondo sutil, icono + / ✓ y radio redondeado.
 */
export function ChipSelector<T = string>({
  items,
  value,
  onSelect,
  onToggle,
  label,
  labelVariant = 'default',
  disabled = false,
  icon: defaultIcon,
  showIcons = true,
  size = 'sm',
  className = '',
  chipsClassName = '',
}: ChipSelectorProps<T>) {
  const hasSelectionModel = Array.isArray(value);

  const handleItemClick = (item: ChipSelectorItem<T>) => {
    if (disabled || item.disabled) return;
    onToggle?.(item.value);
    onSelect?.(item.value);
  };

  const containerClasses = label
    ? cn('flex flex-col gap-1.5', className)
    : cn('flex flex-col', className);

  const chipsWrapperClasses = cn(
    'flex flex-wrap gap-1.5',
    size === 'default' && 'gap-2',
    chipsClassName
  );

  return (
    <div className={containerClasses}>
      {label && (
        <span
          className={cn(
            labelVariant === 'eyebrow'
              ? 'text-[11px] font-semibold text-secondary-color uppercase tracking-wider select-none'
              : 'text-xs font-semibold text-primary-color select-none'
          )}
        >
          {label}
        </span>
      )}

      <div className={chipsWrapperClasses}>
        {items.map((item) => {
          const isSelected = hasSelectionModel && value.includes(item.value);
          const isItemDisabled = disabled || item.disabled;

          // Resolución de icono:
          // 1. Icono personalizado del item
          // 2. Icono común (defaultIcon) si existe
          // 3. Iconos automáticos si showIcons es true: Check si está seleccionado, Plus si está inactivo
          let itemIcon: ReactNode = item.icon ?? defaultIcon;
          if (!itemIcon && showIcons) {
            itemIcon = isSelected ? (
              <Check className="size-3 stroke-[2.5] shrink-0" />
            ) : (
              <Plus className="size-3 shrink-0 opacity-70" />
            );
          }

          return (
            <button
              key={String(item.value)}
              type="button"
              disabled={isItemDisabled}
              aria-pressed={hasSelectionModel ? isSelected : undefined}
              onClick={() => handleItemClick(item)}
              className={cn(
                'inline-flex items-center gap-1.5 border transition-all cursor-pointer select-none',
                size === 'sm'
                  ? 'px-2.5 py-1 text-xs font-medium rounded-lg'
                  : 'px-3 py-1.5 text-xs font-semibold rounded-md',
                isSelected
                  ? 'bg-primary text-primary-foreground border-primary shadow-2xs'
                  : 'border-soft background-muted text-secondary-color hover:text-primary-color',
                isItemDisabled && 'opacity-40 cursor-not-allowed pointer-events-none'
              )}
            >
              {itemIcon && <span className="shrink-0">{itemIcon}</span>}
              <span>{item.label}</span>
            </button>
          );
        })}
      </div>
    </div>
  );
}

export default ChipSelector;
