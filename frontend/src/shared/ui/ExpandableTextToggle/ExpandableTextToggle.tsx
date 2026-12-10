import type { MouseEvent } from 'react';
import { cn } from '@/lib/utils';

export interface ExpandableTextToggleProps {
  expanded: boolean;
  disabled?: boolean;
  onToggle: () => void;
  className?: string;
  controls?: string;
  label?: string;
}

export function ExpandableTextToggle({
  expanded,
  disabled = false,
  onToggle,
  className,
  controls,
  label,
}: ExpandableTextToggleProps) {
  const stopDoubleClick = (event: MouseEvent<HTMLButtonElement>) => event.stopPropagation();

  return (
    <button
      type="button"
      className={cn(
        'border-0 bg-transparent p-0 text-xs font-medium text-primary-color hover:underline disabled:pointer-events-none disabled:opacity-50',
        className,
      )}
      aria-expanded={expanded}
      aria-controls={controls}
      aria-label={label ? `${expanded ? 'Ver menos' : 'Ver más'}: ${label}` : undefined}
      disabled={disabled}
      onClick={event => {
        event.stopPropagation();
        onToggle();
      }}
      onDoubleClick={stopDoubleClick}
      onKeyDown={event => {
        // La grilla no debe consumir la activación nativa del botón ni abrir la fila.
        if (event.key === 'Enter' || event.key === ' ') event.stopPropagation();
      }}
    >
      {expanded ? 'Ver menos' : 'Ver más'}
    </button>
  );
}
