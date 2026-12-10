import type { ReactNode } from 'react';
import { Pill } from '@/shared/ui/Pill/Pill';

export interface IndicatorPillProps {
  label: ReactNode;
  icon?: ReactNode;
  title?: string;
  className?: string;
}

/** Superficie canónica para pills neutras con un único icono semántico. */
export function IndicatorPill({ label, icon, title, className = '' }: IndicatorPillProps) {
  return (
    <Pill
      title={title}
      className={`${icon ? '!pl-2.5 !pr-3.5' : ''} max-w-full ${className}`.trim()}
    >
      <span className="flex min-w-0 items-center justify-center gap-1.5 px-0">
        {icon && (
          <span className="flex size-4 shrink-0 items-center justify-center [&_svg]:size-4" aria-hidden="true">
            {icon}
          </span>
        )}
        <span className="truncate pr-0.5 text-secondary-color">{label}</span>
      </span>
    </Pill>
  );
}
