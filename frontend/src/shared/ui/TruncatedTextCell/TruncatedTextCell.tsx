import { cn } from '@/lib/utils';
import { useLayoutEffect, useRef, useState } from 'react';

export interface TruncatedTextCellProps {
  /** Texto a mostrar */
  text?: string | null;
  /** Valor de fallback cuando es nulo o vacío (por defecto '-') */
  fallback?: string;
  /** Longitud máxima a partir de la cual se muestra el botón "ver más..." en modo de una línea (por defecto 30) */
  maxLength?: number;
  /**
   * Cantidad máxima de líneas visibles. Si es mayor que 1, el texto se muestra en varias líneas
   * y "ver más..." aparece sólo cuando el contenido realmente excede ese alto.
   */
  maxLines?: number;
  /** Callback al hacer clic en "ver más..." */
  onViewMore?: () => void;
  /** Etiqueta del botón de expansión (por defecto 'ver más...') */
  viewMoreLabel?: string;
  /** Clases CSS adicionales para el contenedor */
  className?: string;
}

const VIEW_MORE_BUTTON_CLASS =
  'text-sm px-0 text-blue-600 hover:text-blue-700 shrink-0 font-medium cursor-pointer';

interface MultilineTextProps {
  text: string;
  maxLines: number;
  onViewMore?: () => void;
  viewMoreLabel: string;
  className: string;
}

function MultilineText({ text, maxLines, onViewMore, viewMoreLabel, className }: MultilineTextProps) {
  const textRef = useRef<HTMLSpanElement>(null);
  const [isOverflowing, setIsOverflowing] = useState(false);

  useLayoutEffect(() => {
    const element = textRef.current;
    if (!element) return undefined;
    const measure = () => setIsOverflowing(element.scrollHeight > element.clientHeight + 1);
    measure();
    if (typeof ResizeObserver === 'undefined') return undefined;
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    return () => observer.disconnect();
  }, [text, maxLines]);

  return (
    <div className={cn('flex flex-row items-start gap-0.5 min-w-0 max-w-full py-1.5', className)}>
      <span
        ref={textRef}
        className="text-sm text-primary-color font-normal whitespace-normal break-words leading-snug overflow-hidden"
        style={{
          display: '-webkit-box',
          WebkitBoxOrient: 'vertical',
          WebkitLineClamp: maxLines,
        }}
        title={text}
      >
        {text}
      </span>
      {isOverflowing && onViewMore && (
        <button
          type="button"
          onClick={event => {
            event.stopPropagation();
            onViewMore();
          }}
          className={cn(VIEW_MORE_BUTTON_CLASS, 'p-0')}
        >
          {viewMoreLabel}
        </button>
      )}
    </div>
  );
}

/**
 * Celda reutilizable para textos largos en grillas de datos (DataGrid).
 * Muestra el texto truncado y un botón "ver más..." que dispara una acción (ej: abrir Drawer).
 */
export function TruncatedTextCell({
  text,
  fallback = '-',
  maxLength = 30,
  maxLines,
  onViewMore,
  viewMoreLabel = 'ver más',
  className = '',
}: TruncatedTextCellProps) {
  const trimmed = text?.trim();
  if (!trimmed) {
    return <span className="text-xs text-secondary-color">{fallback}</span>;
  }

  if (maxLines && maxLines > 1) {
    return (
      <MultilineText
        text={trimmed}
        maxLines={maxLines}
        onViewMore={onViewMore}
        viewMoreLabel={viewMoreLabel}
        className={className}
      />
    );
  }

  const isLong = trimmed.length > maxLength;

  return (
    <div className={cn('flex items-center gap-1.5 min-w-0 max-w-full', className)}>
      <span className="text-sm text-primary-color truncate font-normal" title={trimmed}>
        {trimmed}
      </span>
      {isLong && onViewMore && (
        <button
          type="button"
          onClick={e => {
            e.stopPropagation();
            onViewMore();
          }}
          className={VIEW_MORE_BUTTON_CLASS}
        >
          {viewMoreLabel}
        </button>
      )}
    </div>
  );
}

export default TruncatedTextCell;
