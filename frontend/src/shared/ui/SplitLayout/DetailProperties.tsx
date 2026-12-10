import { cn } from '@/lib/utils';
import { type ReactNode } from 'react';
import { Pill, type PillProps, type PillType } from '../Pill/Pill';

export interface DetailPropertiesProps {
  children: ReactNode;
  className?: string;
}

export function DetailProperties({ children, className }: DetailPropertiesProps) {
  return (
    <div className={cn('flex flex-col gap-5 w-full text-xs select-none', className)}>
      {children}
    </div>
  );
}

export interface DetailPropertiesSectionProps {
  title: string;
  children: ReactNode;
  action?: ReactNode;
  className?: string;
}

function Section({ title, children, action, className }: DetailPropertiesSectionProps) {
  return (
    <div className={cn('flex flex-col gap-2', className)}>
      <div className="flex items-center justify-between">
        <span className="text-sm font-normal text-secondary-color tracking-wide">{title}</span>
        {action}
      </div>
      <div className="flex flex-col items-start gap-1.5">{children}</div>
    </div>
  );
}

export interface DetailPropertiesItemProps {
  icon?: ReactNode;
  label?: ReactNode;
  children: ReactNode;
  onClick?: () => void;
  className?: string;
}

function Item({ icon, label, children, onClick, className }: DetailPropertiesItemProps) {
  return (
    <button
      type='button'
      onClick={onClick}
      className='w-fit max-w-full m-0 p-0'
    >
      <Pill
        type='ghost'
        variant='slate'
        className={cn(
          'inline-flex items-center gap-2 px-2.5 py-1 rounded-full text-sm',
          className
        )}
      >
        {icon && <span className="shrink-0 flex items-center justify-center text-[var(--text-placeholder-color)]">{icon}</span>}
        {label && <span className="text-secondary-color font-normal shrink-0">{label}:</span>}
        <span className="truncate font-medium">{children}</span>
      </Pill>
    </button>
  );
}

export interface DetailPropertiesGhostPillProps extends Omit<PillProps, 'type'> {
  type?: PillType;
  onClick?: () => void;
}

function DetailGhostPill({
  type = 'regular',
  variant = 'slate',
  onClick,
  className = '',
  children,
  ...props
}: DetailPropertiesGhostPillProps) {
  return (
    <span onClick={onClick} className={onClick ? 'cursor-normal' : undefined}>
      <Pill type={type} variant={variant} className={className} {...props}>
        {children}
      </Pill>
    </span>
  );
}

DetailProperties.Section = Section;
DetailProperties.Item = Item;
DetailProperties.Pill = DetailGhostPill;


