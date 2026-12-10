import { Label } from '@/components/ui/label';
import { cn } from '@/lib/utils';
import { type ReactNode } from 'react';

export interface FormItemProps {
  label?: ReactNode;
  htmlFor?: string;
  required?: boolean;
  hint?: ReactNode;
  error?: ReactNode;
  className?: string;
  labelClassName?: string;
  children: ReactNode;
}

export function FormItem({
  label,
  htmlFor,
  required,
  hint,
  error,
  className,
  labelClassName,
  children,
}: FormItemProps) {
  return (
    <div className={cn('flex flex-col gap-1.5 w-full min-w-0', className)}>
      {label && (
        <Label
          htmlFor={htmlFor}
          className={cn('text-sm font-semibold text-primary-color m-0 gap-0', labelClassName)}
        >
          {label}
          {required && <span className="text-orange-500 ml-1 font-bold">*</span>}
        </Label>
      )}
      {children}
      {hint && !error && (
        <span className="mt-0 text-xs text-secondary-color">{hint}</span>
      )}
      {error && (
        <span className="text-xs text-red-500 font-medium mt-0.5">{error}</span>
      )}
    </div>
  );
}

const GRID_COLS_MAP: Record<number, string> = {
  1: 'grid-cols-1',
  2: 'grid-cols-1 sm:grid-cols-2',
  3: 'grid-cols-1 sm:grid-cols-3',
  4: 'grid-cols-1 sm:grid-cols-2 md:grid-cols-4',
};

export interface FormGridProps {
  cols?: 1 | 2 | 3 | 4;
  className?: string;
  children: ReactNode;
}

export function FormGrid({ cols = 2, className, children }: FormGridProps) {
  const colsClass = GRID_COLS_MAP[cols] || GRID_COLS_MAP[2];
  return (
    <div className={cn('grid gap-3 w-full', colsClass, className)}>
      {children}
    </div>
  );
}

import { Title, Subtitle, FormTitle, FormSubtitle } from '../Typography';
import { FormHeader } from '../FormHeader';
export { Title, Subtitle, FormTitle, FormSubtitle, FormHeader };

export interface FormSectionProps {
  id?: string;
  title?: ReactNode;
  description?: ReactNode;
  cols?: 1 | 2 | 3 | 4;
  className?: string;
  children: ReactNode;
}

export function FormSection({ id, title, description, cols, className, children }: FormSectionProps) {
  return (
    <div id={id} className={cn('flex flex-col gap-2.5 w-full', className)}>
      <FormHeader title={title} subtitle={description} />
      {cols ? (
        <FormGrid cols={cols}>{children}</FormGrid>
      ) : (
        children
      )}
    </div>
  );
}

export function FormLayout({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <div className={cn('flex flex-col gap-5 w-full', className)}>{children}</div>;
}

import { AdaptiveGrid } from '../AdaptiveGrid/AdaptiveGrid';

FormLayout.Item = FormItem;
FormLayout.Grid = FormGrid;
FormLayout.AdaptiveGrid = AdaptiveGrid;
FormLayout.Section = FormSection;
FormLayout.Title = FormTitle;
FormLayout.Subtitle = FormSubtitle;
FormLayout.Header = FormHeader;

export { AdaptiveGrid };
export default FormLayout;
