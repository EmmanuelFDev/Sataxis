import { Activity, type LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';
import { Pill } from '@/shared/ui/Pill/Pill';

/**
 * Única referencia visual al Worker. Cambiar este icono actualiza tanto la
 * navegación como todos los estados operativos representados por WorkerPill.
 */
export const WorkerIcon: LucideIcon = Activity;

export interface WorkerPillProps {
  children?: ReactNode;
  title?: string;
  className?: string;
  /** Usa sólo el icono cuando el espacio disponible no admite la etiqueta. */
  compact?: boolean;
}

export function WorkerPill({
  children = 'Pendiente en Worker',
  title = 'El Worker debe procesar esta operación antes de habilitar nuevas acciones.',
  className,
  compact = false,
}: WorkerPillProps) {
  const accessibleLabel = typeof children === 'string' ? children : 'Pendiente en Worker';

  return (
    <Pill
      variant="slate"
      type="muted"
      size="sm"
      title={title}
      className={`${compact ? '!px-1.5' : ''} ${className ?? ''}`.trim()}
    >
      <span
        className="flex items-center gap-1"
        role={compact ? 'img' : undefined}
        aria-label={compact ? accessibleLabel : undefined}
      >
        <WorkerIcon className="h-3 w-3 shrink-0" aria-hidden="true" />
        {!compact && <span>{children}</span>}
      </span>
    </Pill>
  );
}
