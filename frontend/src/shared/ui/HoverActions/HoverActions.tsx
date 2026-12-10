import Button from '@/components/ui/AxisButton/Button';
import { cn } from '@/lib/utils';
import type { MouseEventHandler, ReactNode } from 'react';

export interface HoverActionItem {
  id: string;
  label: string;
  content: ReactNode;
  onClick?: MouseEventHandler<HTMLButtonElement>;
  disabled?: boolean;
  className?: string;
}

export interface HoverActionsProps {
  trigger: ReactNode;
  actions: HoverActionItem[];
  leadingContent?: ReactNode;
  align?: 'start' | 'center' | 'end';
  ariaLabel?: string;
  className?: string;
  actionsClassName?: string;
}

const alignmentClasses = {
  start: 'left-0 items-start',
  center: 'left-1/2 -translate-x-1/2 items-center',
  end: 'right-0 items-end',
} as const;

/**
 * Revela una barra de acciones compactas debajo de cualquier trigger.
 * La barra permanece disponible por hover y por foco de teclado.
 */
export function HoverActions({
  trigger,
  actions,
  leadingContent,
  align = 'end',
  ariaLabel = 'Acciones rápidas',
  className,
  actionsClassName,
}: HoverActionsProps) {
  return (
    <div className={cn('group/hover-actions relative inline-flex flex-col', className)}>
      <div className="relative z-10">{trigger}</div>

      <div
        className={cn(
          'absolute top-full z-30 flex pt-1 opacity-0 translate-y-1 pointer-events-none transition-[opacity,transform] duration-150',
          'group-hover/hover-actions:opacity-100 group-hover/hover-actions:translate-y-0 group-hover/hover-actions:pointer-events-auto',
          'group-focus-within/hover-actions:opacity-100 group-focus-within/hover-actions:translate-y-0 group-focus-within/hover-actions:pointer-events-auto',
          alignmentClasses[align],
        )}
      >
        <div
          role="toolbar"
          aria-label={ariaLabel}
          className={cn(
            'flex min-w-max items-center gap-0.5 bg-transparent px-1 py-0.5',
            actionsClassName,
          )}
        >
          {leadingContent ? (
            <span className="px-1 text-[11px] font-normal text-secondary-color select-none">
              {leadingContent}
            </span>
          ) : null}

          {actions.map((action) => (
            <Button
              key={action.id}
              type="button"
              variant="ghost"
              size="xs"
              aria-label={action.label}
              title={action.label}
              disabled={action.disabled}
              focusRing={false}
              onClick={action.onClick}
              className={cn(
                'size-7 min-w-7 p-0 rounded-md bg-transparent text-secondary-color hover:text-primary-color',
                'focus:ring-0 focus-visible:ring-0 focus-visible:outline-none',
                action.className,
              )}
            >
              {action.content}
            </Button>
          ))}
        </div>
      </div>
    </div>
  );
}

export default HoverActions;
