import { cn } from '@/lib/utils';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';

export interface DashboardSectionActionProps {
  children: ReactNode;
  to?: string;
  state?: unknown;
  onClick?: () => void;
  endIcon?: ReactNode;
  className?: string;
}

/** Acción terciaria canónica para encabezados de widgets del dashboard. */
export function DashboardSectionAction({
  children,
  to,
  state,
  onClick,
  endIcon,
  className,
}: DashboardSectionActionProps) {
  const classes = cn(
    'inline-flex items-center gap-0.5 rounded px-1.5 py-0.5 text-xs font-medium',
    'text-secondary-color no-underline transition-colors hover:text-primary-color',
    'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-slate-300',
    className,
  );
  const content = (
    <>
      <span>{children}</span>
      {endIcon}
    </>
  );

  if (to) {
    return (
      <Link to={to} state={state} className={classes}>
        {content}
      </Link>
    );
  }

  return (
    <button type="button" onClick={onClick} className={cn(classes, 'cursor-pointer')}>
      {content}
    </button>
  );
}

export default DashboardSectionAction;
