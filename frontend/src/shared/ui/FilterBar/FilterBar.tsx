import type { ReactNode } from "react";

export interface FilterBarProps {
  left?: ReactNode;
  right?: ReactNode;
  children?: ReactNode;
  className?: string;
  variant?: 'default' | 'tab-header';
}

export function FilterBar({ left, right, children, className = "", variant = 'default' }: FilterBarProps) {
  const variantClassName = variant === 'tab-header'
    ? 'border-b border-[var(--table-border-color)] px-4 py-3'
    : '';
  const classes = `filterBarInner ${variantClassName} ${className}`.trim();

  if (children) {
    return (
      <div className={`${classes} filterBarContent`.trim()}>
        {children}
      </div>
    );
  }

  return (
    <div className="">
      <div className={classes}>
        <div className="filterBarLeft">{left}</div>
        {right && <div className="filterBarRight">{right}</div>}
      </div>
    </div>
  );
}
