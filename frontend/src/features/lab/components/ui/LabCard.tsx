import type { ReactNode } from 'react';
import { HighlightedText } from '@/shared/ui/HighlightedText';

export interface LabCardProps {
  title?: string;
  badge?: string;
  subtitle?: string;
  children: ReactNode;
  className?: string;
}

export function LabCard({
  title,
  badge,
  subtitle,
  children,
  className = '',
}: LabCardProps) {
  return (
    <div className={`p-4 bg-white rounded-xl border border-soft shadow-xs flex flex-col gap-3 ${className}`}>
      {(title || badge || subtitle) && (
        <div className="flex items-center justify-between border-b border-soft pb-2">
          <div>
            {title && <span className="text-xs font-semibold text-slate-800 block">{title}</span>}
            {subtitle && <p className="text-xs text-placeholder-color mt-0.5">{subtitle}</p>}
          </div>
          {badge && (
            <HighlightedText className="text-xs font-mono px-2 py-0.5 rounded-md">
              {badge}
            </HighlightedText>
          )}
        </div>
      )}
      {children}
    </div>
  );
}
