import type { HTMLAttributes, ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { DashboardCard } from '@/shared/ui/Dashboard/DashboardCard';

export interface DrawerListItemProps extends Omit<HTMLAttributes<HTMLDivElement>, 'title'> {
  title: ReactNode;
  icon?: ReactNode;
  headerMeta?: ReactNode;
  trailing?: ReactNode;
  footer?: ReactNode;
  footerAction?: ReactNode;
  selected?: boolean;
  unread?: boolean;
  busy?: boolean;
  children?: ReactNode;
}

/** Fila canónica para listados dentro de drawers, con icono inicial opcional. */
export function DrawerListItem({
  title,
  icon,
  headerMeta,
  trailing,
  footer,
  footerAction,
  selected = false,
  unread = false,
  busy = false,
  children,
  className,
  ...props
}: DrawerListItemProps) {
  return (
    <DashboardCard
      variant="open"
      className={cn(
        'flex min-w-0 flex-row items-start gap-3 overflow-visible rounded-[0.875rem] !bg-background px-3 py-3',
        selected && '!bg-blue-50 shadow-[inset_0_0_0_1px_rgb(59_130_246_/_22%)]',
        busy ? 'cursor-default opacity-60' : 'cursor-pointer',
        className,
      )}
      {...props}
    >
      {icon && <div className="mt-0.5 shrink-0">{icon}</div>}
      <div className="flex h-full min-w-0 flex-1 flex-col">
        <div className="min-w-0 rounded-lg outline-none">
          <div className="flex min-w-0 items-start justify-between gap-3">
            <div className="flex min-w-0 items-start gap-2">
              <h3 className={cn(
                'm-0 min-w-0 break-words text-left text-sm leading-snug text-primary-color',
                unread ? 'font-semibold' : 'font-medium',
              )}>
                {title}
              </h3>
              {unread && (
                <span className="mt-1.5 size-2 shrink-0 rounded-full bg-blue-500" aria-label="No leído" title="No leído" />
              )}
            </div>
            {(headerMeta || trailing) && <div className="flex shrink-0 items-center gap-2">
              {headerMeta}
              {trailing}
            </div>}
          </div>
          {children}
        </div>
        {(footer || footerAction) && <div className="mt-auto flex min-w-0 items-center justify-between gap-3 pt-2">
          <div className="min-w-0">{footer}</div>
          {footerAction && <div className="shrink-0">{footerAction}</div>}
        </div>}
      </div>
    </DashboardCard>
  );
}
