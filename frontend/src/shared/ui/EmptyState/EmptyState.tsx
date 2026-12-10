import type { ReactNode } from 'react';
import { cn } from '@/lib/utils';

export type EmptyStateSize = 'sm' | 'md' | 'lg';
export type EmptyStateIconTone = 'neutral' | 'success';

export interface EmptyStateProps {
  icon?: ReactNode;
  iconTone?: EmptyStateIconTone;
  title?: ReactNode;
  description?: ReactNode;
  action?: ReactNode;
  size?: EmptyStateSize;
  className?: string;
}

const SIZE_CLASSES: Record<EmptyStateSize, string> = {
  sm: 'px-5 py-6 gap-1.5',
  md: 'px-6 py-10 gap-2',
  lg: 'min-h-64 px-6 py-12 gap-2.5',
};

const ICON_TONE_CLASSES: Record<EmptyStateIconTone, string> = {
  neutral: 'text-secondary-color/50',
  success: 'text-emerald-500',
};

/**
 * Estado vacío canónico para paneles, tabs y secciones sin contenido.
 * Sigue el mismo patrón limpio sin caja exterior que la vista de reportes:
 * ícono sutil directo, título, descripción y acción opcional.
 */
export function EmptyState({
  icon,
  iconTone = 'neutral',
  title,
  description,
  action,
  size = 'md',
  className,
}: EmptyStateProps) {
  return (
    <div
      className={cn(
        'flex w-full min-w-0 flex-col items-center justify-center text-center',
        SIZE_CLASSES[size],
        className,
      )}
    >
      {icon && (
        <div
          className={cn(
            'mb-1 flex shrink-0 items-center justify-center [&>svg]:size-8',
            ICON_TONE_CLASSES[iconTone],
          )}
          aria-hidden="true"
        >
          {icon}
        </div>
      )}
      {(title || description) && (
        <div className="space-y-1 max-w-md">
          {title && (
            <strong
              className={cn(
                'block font-semibold text-primary-color',
                size === 'sm' ? 'text-xs' : 'text-sm',
              )}
            >
              {title}
            </strong>
          )}
          {description && (
            <p className="m-0 text-xs leading-relaxed text-secondary-color">
              {description}
            </p>
          )}
        </div>
      )}
      {action && <div className="mt-2">{action}</div>}
    </div>
  );
}
