import type { ReactNode } from 'react';
import { FormLayout } from '@/shared/ui/FormLayout';
import { SelectorPanel } from '@/shared/ui/ItemListSelector';

export interface LabSectionProps {
  title: ReactNode;
  description?: ReactNode;
  children: ReactNode;
  headerAction?: ReactNode;
  className?: string;
  maxHeight?: string;
  withPanel?: boolean;
}

export function LabSection({
  title,
  description,
  children,
  headerAction,
  className = '',
  maxHeight = 'max-h-none',
  withPanel = true,
}: LabSectionProps) {
  return (
    <div className="flex flex-col gap-5">
      <div className={`flex gap-5 flex-col ${className}`}>
        <div className="flex items-center justify-between gap-5 flex-wrap">
          <div className="flex flex-col gap-0.5">
            <FormLayout.Title>{title}</FormLayout.Title>
            {description && <FormLayout.Subtitle>{description}</FormLayout.Subtitle>}
          </div>
          {headerAction}
        </div>
        {withPanel ? (
          <SelectorPanel maxHeight={maxHeight}>
            {children}
          </SelectorPanel>
        ) : (
          children
        )}
      </div>
    </div>
  );
}
