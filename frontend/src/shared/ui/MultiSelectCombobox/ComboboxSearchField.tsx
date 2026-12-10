import { forwardRef, type KeyboardEventHandler } from 'react';
import { Loader2, Search, X } from 'lucide-react';
import { cn } from '@/lib/utils';

export interface ComboboxSearchFieldProps {
  value: string;
  placeholder: string;
  onChange: (value: string) => void;
  onKeyDown?: KeyboardEventHandler<HTMLInputElement>;
  loading?: boolean;
  autoFocus?: boolean;
  surface?: 'muted' | 'transparent';
}

/** Search field shared by canonical comboboxes and table-filter submenus. */
export const ComboboxSearchField = forwardRef<HTMLInputElement, ComboboxSearchFieldProps>(
  function ComboboxSearchField({
    value,
    placeholder,
    onChange,
    onKeyDown,
    loading = false,
    autoFocus = false,
    surface = 'muted',
  }, ref) {
    return (
      <div className={cn(
        'flex items-center gap-2 border-b border-soft px-2.5 py-2',
        surface === 'muted' && 'bg-zinc-50/50 /30',
        surface === 'transparent' && 'bg-transparent',
      )}>
        <Search className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
        <input
          ref={ref}
          autoFocus={autoFocus}
          type="text"
          value={value}
          onChange={event => onChange(event.target.value)}
          onKeyDown={onKeyDown}
          placeholder={placeholder}
          className="w-full rounded-none border-none bg-transparent p-0 text-xs text-primary-color outline-none placeholder:text-secondary-color focus:ring-0"
        />
        {loading && <Loader2 className="size-3 shrink-0 animate-spin text-secondary-color" aria-hidden="true" />}
        {value && (
          <button
            type="button"
            onClick={() => onChange('')}
            className="cursor-pointer border-none bg-transparent p-0.5 text-secondary-color hover:text-primary-color"
            aria-label="Limpiar búsqueda"
          >
            <X className="size-3" aria-hidden="true" />
          </button>
        )}
      </div>
    );
  },
);
