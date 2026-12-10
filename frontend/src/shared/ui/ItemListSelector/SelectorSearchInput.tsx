import type { KeyboardEvent, ReactNode } from 'react';
import { Search, X } from 'lucide-react';
import { Input } from '@/components/ui/input';
import { cn } from '@/lib/utils';

interface SelectorSearchInputProps {
  value: string;
  placeholder: string;
  disabled?: boolean;
  maxLength?: number;
  onChange: (value: string) => void;
  onClear: () => void;
  onKeyDown?: (event: KeyboardEvent<HTMLInputElement>) => void;
  onKeyUp?: (event: KeyboardEvent<HTMLInputElement>) => void;
  endSlot?: ReactNode;
  className?: string;
}

/** Buscador canónico para listados y selectores de entidades. */
export function SelectorSearchInput({
  value,
  placeholder,
  disabled = false,
  maxLength,
  onChange,
  onClear,
  onKeyDown,
  onKeyUp,
  endSlot,
  className,
}: SelectorSearchInputProps) {
  return (
    <div className={cn('flex w-full shrink-0 items-center gap-2', className)}>
      <div className="relative min-w-0 flex-1">
        <Search className="pointer-events-none absolute left-2.5 top-1/2 z-10 size-4 -translate-y-1/2 text-placeholder-color" />
        <Input
          type="text"
          value={value}
          disabled={disabled}
          maxLength={maxLength}
          onChange={(event) => onChange(event.target.value)}
          onKeyDown={onKeyDown}
          onKeyUp={onKeyUp}
          placeholder={placeholder}
          className="!rounded-md !pl-8 !pr-8"
        />
        {value && (
          <button
            type="button"
            disabled={disabled}
            onClick={onClear}
            className="absolute right-2 top-1/2 -translate-y-1/2 rounded-full p-0.5 text-placeholder-color transition-colors hover:bg-muted hover:text-slate-600 disabled:cursor-not-allowed"
            aria-label="Limpiar búsqueda"
          >
            <X className="size-3.5" />
          </button>
        )}
      </div>
      {endSlot && <div className="w-[190px] shrink-0">{endSlot}</div>}
    </div>
  );
}

