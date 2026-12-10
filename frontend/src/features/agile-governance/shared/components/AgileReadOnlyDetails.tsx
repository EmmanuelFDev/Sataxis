import type { ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { AgileEntityReference, AgileStatus } from '../domain/agileCommon.types';

const GRID_COLS = {
  1: 'grid-cols-1',
  2: 'grid-cols-1 sm:grid-cols-2',
  3: 'grid-cols-1 sm:grid-cols-3',
} as const;

export function AgileReadOnlyGrid({
  children,
  cols = 2,
  className,
}: {
  children: ReactNode;
  cols?: keyof typeof GRID_COLS;
  className?: string;
}) {
  return <dl className={cn('grid w-full gap-x-6 gap-y-4', GRID_COLS[cols], className)}>{children}</dl>;
}
export function AgileReadOnlyField({
  label,
  value,
  children,
  multiline = false,
  className,
}: {
  label: string;
  value?: ReactNode;
  children?: ReactNode;
  multiline?: boolean;
  className?: string;
}) {
  const content = children ?? value;
  const hasContent = content !== null && content !== undefined && content !== '';

  return (
    <div className={cn('min-w-0', className)}>
      <dt className="text-xs font-medium text-secondary-color">{label}</dt>
      <dd className={cn(
        'mt-1 text-sm font-medium text-primary-color',
        multiline ? 'whitespace-pre-wrap break-words leading-6' : 'truncate',
        !hasContent && 'font-normal text-placeholder-color',
      )}>
        {hasContent ? content : 'Sin informar'}
      </dd>
    </div>
  );
}

export function AgileReadOnlyStatus({ status }: { status: AgileStatus }) {
  return (
    <Pill
      variant={status === 'Activo' ? 'emerald' : 'slate'}
      type="muted"
      size="sm"
      showIcon
      glowColor={status === 'Activo' ? 'success' : 'neutral'}
    >
      {status}
    </Pill>
  );
}

export function agileReferenceLabel(reference: AgileEntityReference | null): string {
  if (!reference) return '';
  return reference.code ? `${reference.name} · ${reference.code}` : reference.name;
}
