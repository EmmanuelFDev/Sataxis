import type { ReactNode } from 'react';
import { cn } from '@/lib/utils';

export interface BlockingNoticeProps {
  children: ReactNode;
  title?: ReactNode;
  action?: ReactNode;
  className?: string;
}
/**
 * Mensaje contextual para explicar por qué una sección o acción está bloqueada.
 * Debe mostrarse junto al contenido afectado; no reemplaza errores transitorios ni toasts.
 */
export function BlockingNotice({
  children,
  title,
  action,
  className,
}: BlockingNoticeProps) {
  return (
    <div
      role="status"
      aria-live="polite"
      className={cn(
        'flex items-start justify-between gap-3 rounded-lg border border-soft bg-[var(--background-muted)] px-3 py-2 text-xs text-secondary-color',
        className,
      )}
    >
      <div className="min-w-0">
        {title && <strong className="mb-0.5 block text-primary-color">{title}</strong>}
        <div>{children}</div>
      </div>
      {action && <div className="shrink-0">{action}</div>}
    </div>
  );
}
