import type { ReactNode } from 'react';

interface CertificationSummarySectionHeaderProps {
  title: string;
  icon?: ReactNode;
  subtitle?: string;
  action?: ReactNode;
  controls?: ReactNode;
}

export function CertificationSummarySectionHeader({
  title,
  icon,
  subtitle,
  action,
  controls,
}: CertificationSummarySectionHeaderProps) {
  return (
    <header className="mb-4 min-w-0">
      <div className="flex min-w-0 items-start justify-between gap-4">
        <div className="flex min-w-0 items-center gap-2">
          {icon && <span className="inline-flex size-4 shrink-0 items-center justify-center text-primary-color">{icon}</span>}
          <h3 className="m-0 min-w-0 text-sm font-semibold leading-tight text-primary-color">{title}</h3>
        </div>
        {action && <div className="shrink-0 text-xs font-normal text-secondary-color">{action}</div>}
      </div>
      {(subtitle || controls) && (
        <div className="mt-0.5 flex min-w-0 items-center justify-between gap-4">
          {subtitle && (
            <p className="m-0 min-w-0 flex-1 text-xs leading-4 text-secondary-color whitespace-normal break-words">
              {subtitle}
            </p>
          )}
          {controls && <div className="flex shrink-0 items-center gap-2">{controls}</div>}
        </div>
      )}
    </header>
  );
}
