import type { ReactNode } from 'react';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import { cn } from '@/lib/utils';

export interface TableFilterSelectOption {
  value: string;
  label: ReactNode;
}

export interface TableFilterSelectProps {
  value: string;
  options: readonly TableFilterSelectOption[];
  onValueChange: (value: string) => void;
  icon: ReactNode;
  placeholder?: string;
  ariaLabel: string;
  className?: string;
  disabled?: boolean;
}

/** Select compacto para filtros de tabla. Conserva el menú canónico y diferencia el trigger de un campo de formulario. */
export function TableFilterSelect({
  value,
  options,
  onValueChange,
  icon,
  placeholder,
  ariaLabel,
  className,
  disabled,
}: TableFilterSelectProps) {
  return (
    <Select value={value} onValueChange={onValueChange} disabled={disabled}>
      <SelectTrigger
        size="sm"
        aria-label={ariaLabel}
        className={cn(
          'h-8 w-fit max-w-64 !rounded-full px-3 text-xs shadow-none gap-2',
          className,
        )}
      >
        <span className="flex min-w-0 flex-1 items-center gap-1.5 text-left">
          {icon ? (
            <span className="inline-flex shrink-0 items-center text-secondary-color [&_svg]:size-4" aria-hidden="true">
              {icon}
            </span>
          ) : null}
          <span className="truncate">
            <SelectValue placeholder={placeholder} />
          </span>
        </span>
      </SelectTrigger>
      <SelectContent>
        {options.map(option => (
          <SelectItem key={option.value} value={option.value}>
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}
