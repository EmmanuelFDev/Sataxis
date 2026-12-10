import { cn } from '@/lib/utils';
import { ArrowDown, ArrowUp, Trash2 } from 'lucide-react';
import { type ReactNode } from 'react';

export interface ScopeDimensionCardProps {
  /** Índice o número de la dimensión en la secuencia (1-indexed) */
  index: number;
  /** Título principal de la entidad o dimensión */
  title: string;
  /** Subtítulo o descripción breve */
  description?: string;
  /** Icono representativo de la entidad */
  icon?: ReactNode;
  /** Si es el primer elemento de la lista (deshabilita subir) */
  isFirst?: boolean;
  /** Si es el último elemento de la lista (deshabilita bajar) */
  isLast?: boolean;
  /** Callback para mover hacia arriba */
  onMoveUp?: () => void;
  /** Callback para mover hacia abajo */
  onMoveDown?: () => void;
  /** Callback para eliminar la dimensión */
  onRemove?: () => void;
  /** Contenido interno de la tarjeta (selectores, switches, etc.) */
  children: ReactNode;
  /** Clases CSS adicionales */
  className?: string;
}

/**
 * Componente ScopeDimensionCard:
 * Encapsula la tarjeta estructural de cada dimensión dentro de una cadena de intersección.
 * Gestiona de forma limpia la numeración, encabezado, acciones de reordenamiento y eliminación.
 */
export function ScopeDimensionCard({
  index,
  title,
  description,
  icon,
  isFirst = false,
  isLast = false,
  onMoveUp,
  onMoveDown,
  onRemove,
  children,
  className,
}: ScopeDimensionCardProps) {
  return (
    <div
      className={cn(
        'p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-3.5 shadow-2xs transition-colors',
        className
      )}
    >
      {/* Cabecera de la Dimensión con Acciones de Reordenamiento */}
      <div className="flex items-center justify-between border-b border-soft pb-2.5">
        <div className="flex items-center gap-3 min-w-0">
          <div className="size-6 rounded-full bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 flex items-center justify-center text-xs font-bold shrink-0">
            {index}
          </div>

          <div className="flex items-center gap-2 min-w-0">
            {icon && <span className="shrink-0 text-primary-color">{icon}</span>}
            <span className="text-xs font-bold text-primary-color truncate">{title}</span>
            {description && (
              <span className="text-[11px] text-secondary-color truncate">
                ({description})
              </span>
            )}
          </div>
        </div>

        {/* Botonera de Control: Subir, Bajar, Eliminar */}
        <div className="flex items-center gap-1 shrink-0">
          {onMoveUp && (
            <button
              type="button"
              disabled={isFirst}
              onClick={onMoveUp}
              className="p-1 rounded text-secondary-color hover:text-primary-color border-none bg-transparent disabled:opacity-30 cursor-pointer transition-colors"
              title="Mover antes"
            >
              <ArrowUp className="size-3.5" />
            </button>
          )}

          {onMoveDown && (
            <button
              type="button"
              disabled={isLast}
              onClick={onMoveDown}
              className="p-1 rounded text-secondary-color hover:text-primary-color border-none bg-transparent disabled:opacity-30 cursor-pointer transition-colors"
              title="Mover después"
            >
              <ArrowDown className="size-3.5" />
            </button>
          )}

          {onRemove && (
            <button
              type="button"
              onClick={onRemove}
              className="p-1 rounded text-rose-500 hover:bg-rose-50 dark:hover:bg-rose-950/30 border-none bg-transparent cursor-pointer transition-colors"
              title="Quitar dimensión"
            >
              <Trash2 className="size-3.5" />
            </button>
          )}
        </div>
      </div>

      {/* Cuerpo de la Dimensión */}
      <div className="flex flex-col gap-2.5 w-full">
        {children}
      </div>
    </div>
  );
}
