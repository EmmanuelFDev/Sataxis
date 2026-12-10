import type { ReactNode } from 'react';
import { X } from 'lucide-react';
import { filterPillClassName, filterPillRemoveButtonClassName } from './filterPillStyles';

interface RemovableFilterPillProps {
  label: ReactNode;
  value: ReactNode;
  onRemove: () => void;
  removeLabel: string;
  title?: string;
  className?: string;
}

export function RemovableFilterPill({
  label,
  value,
  onRemove,
  removeLabel,
  title,
  className = '',
}: RemovableFilterPillProps) {
  return (
    <span
      className={`${filterPillClassName} ${className}`.trim()}
      title={title}
    >
      <span className="font-medium">{label}</span>
      <span className="max-w-64 truncate text-secondary-color">{value}</span>
      <button
        type="button"
        onClick={onRemove}
        className={filterPillRemoveButtonClassName}
        aria-label={removeLabel}
        title={removeLabel}
      >
        <X className="size-3.5" aria-hidden="true" />
      </button>
    </span>
  );
}
