import React, { useState } from 'react';
import { ChevronDown, Loader2 } from 'lucide-react';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import { cn } from '@/lib/utils';

export interface GroupButtonOption<T = string> {
  value: T;
  label: React.ReactNode;
  icon?: React.ReactNode;
  disabled?: boolean;
  destructive?: boolean;
  onClick?: () => void;
}

export interface GroupButtonProps<T = string> {
  title?: React.ReactNode;
  label?: React.ReactNode;
  value?: T;
  icon?: React.ReactNode;
  options: GroupButtonOption<T>[];
  onSelect?: (value: T) => void;
  onPrimaryClick?: () => void;
  variant?: 'primary' | 'blue' | 'outline' | 'ghost';
  size?: 'xs' | 'sm' | 'md' | 'lg';
  disabled?: boolean;
  loading?: boolean;
  className?: string;
  dropdownAlign?: 'start' | 'end' | 'center';
}

const sizeClasses = {
  xs: {
    container: 'h-7 max-h-full text-sm rounded-xl',
    mainBtn: '!px-2 text-sm',
    triggerBtn: '!px-1.5',
    chevron: 'size-3.5',
  },
  sm: {
    container: 'h-7.5 max-h-full text-sm rounded-md',
    mainBtn: '!px-2.5 text-sm',
    triggerBtn: '!px-2',
    chevron: 'size-3.5',
  },
  md: {
    container: 'h-8.5 max-h-full text-sm rounded-lg',
    mainBtn: '!px-3.5 text-sm',
    triggerBtn: '!px-2.5',
    chevron: 'size-4',
  },
  lg: {
    container: 'h-10 max-h-full text-base rounded-lg',
    mainBtn: '!px-4 text-base',
    triggerBtn: '!px-3',
    chevron: 'size-4',
  },
};

const variantClasses = {
  primary: {
    container:
      'bg-[rgba(3,7,18,0.95)] !text-white border border-white/15 shadow-[inset_0_1px_0_rgba(255,255,255,0.25),0_1px_2px_rgba(0,0,0,0.1)]',
    divider: 'bg-white/15',
    chevron: '!text-white',
    text: '!text-white',
  },
  blue: {
    container:
      'bg-[#1d64f2] !text-white border border-[#1557c0] shadow-[inset_0_1px_0_rgba(255,255,255,0.25),0_1px_2px_rgba(0,0,0,0.1)]',
    divider: 'bg-[#1557c0]',
    chevron: '!text-white',
    text: '!text-white',
  },
  outline: {
    container: 'bg-white text-slate-800 border border-slate-300 shadow-xs dark:bg-slate-900 dark:text-slate-100 dark:border-slate-700',
    divider: 'bg-slate-300 dark:bg-slate-700',
    chevron: 'text-slate-700 dark:text-slate-300',
    text: 'text-slate-800 dark:text-slate-100',
  },
  ghost: {
    container:
      'bg-transparent text-secondary-color hover:text-primary-color hover:bg-[var(--background-muted)] border border-transparent shadow-none transition-colors group',
    divider: 'bg-border-soft',
    chevron: 'text-secondary-color group-hover:text-primary-color transition-colors',
    text: 'text-secondary-color group-hover:text-primary-color transition-colors',
  },
};

export function GroupButton<T = string>({
  title,
  label,
  value,
  icon,
  options = [],
  onSelect,
  onPrimaryClick,
  variant = 'outline',
  size = 'xs',
  disabled = false,
  loading = false,
  className = '',
  dropdownAlign = 'end',
}: GroupButtonProps<T>) {
  const [open, setOpen] = useState(false);

  const selectedOption = value !== undefined ? options.find((opt) => opt.value === value) : undefined;
  const displayTitle = title ?? label ?? selectedOption?.label ?? options[0]?.label;
  const displayIcon = icon ?? selectedOption?.icon;

  const currentSize = sizeClasses[size] ?? sizeClasses.xs;
  const currentVariant = variantClasses[variant] ?? variantClasses.primary;

  const handleMainClick = (e: React.MouseEvent<HTMLButtonElement>) => {
    e.stopPropagation();
    if (disabled || loading) return;
    if (onPrimaryClick) {
      onPrimaryClick();
    } else {
      setOpen((prev) => !prev);
    }
  };

  const handleOptionSelect = (option: GroupButtonOption<T>) => {
    if (disabled || option.disabled) return;
    option.onClick?.();
    onSelect?.(option.value);
    setOpen(false);
  };

  return (
    <DropdownMenu open={open} onOpenChange={setOpen}>
      <div
        className={cn(
          'inline-flex items-stretch select-none overflow-hidden max-h-full shrink-0 !p-0 !m-0',
          currentSize.container,
          currentVariant.container,
          (disabled || loading) && 'opacity-60 cursor-not-allowed pointer-events-none',
          className
        )}
      >
        <button
          type="button"
          onClick={handleMainClick}
          disabled={disabled || loading}
          style={{ padding: 0, margin: 0, border: 0, height: '100%' }}
          className={cn(
            'flex items-center justify-center font-medium !outline-none !border-0 !m-0 !py-0 cursor-pointer bg-transparent h-full',
            variant === 'ghost' ? '!pr-1 !pl-2' : currentSize.mainBtn,
            currentVariant.text
          )}
        >
          {displayIcon && <span className="mr-1.5 shrink-0 flex items-center">{displayIcon}</span>}
          <span
            style={{ transform: 'translateY(1px)' }}
            className={cn('font-medium leading-none inline-flex items-center', currentVariant.text)}
          >
            {displayTitle}
          </span>
        </button>

        {variant !== 'ghost' && (
          <div className={cn('w-[1px] self-stretch shrink-0 !m-0', currentVariant.divider)} aria-hidden="true" />
        )}

        <DropdownMenuTrigger asChild>
          <button
            type="button"
            disabled={disabled || loading}
            aria-label="Más opciones"
            style={{ padding: 0, margin: 0, border: 0, height: '100%' }}
            className={cn(
              'flex items-center justify-center !outline-none !border-0 !m-0 !py-0 cursor-pointer bg-transparent h-full',
              variant === 'ghost' ? '!pl-0 !pr-1.5' : currentSize.triggerBtn
            )}
          >
            {loading ? (
              <Loader2 className={cn('animate-spin shrink-0', currentSize.chevron, currentVariant.chevron)} />
            ) : (
              <ChevronDown
                className={cn(
                  'transition-transform duration-200 shrink-0 stroke-[2.5]',
                  currentSize.chevron,
                  currentVariant.chevron,
                  open && 'rotate-180'
                )}
              />
            )}
          </button>
        </DropdownMenuTrigger>
      </div>

      <DropdownMenuContent
        align={dropdownAlign}
        sideOffset={6}
        className="min-w-[120px] p-1 bg-white dark:bg-slate-900 border border-slate-200 dark:border-slate-800 shadow-md rounded-lg"
      >
        {options.map((option) => (
          <DropdownMenuItem
            key={String(option.value)}
            disabled={option.disabled}
            onClick={() => handleOptionSelect(option)}
            className={cn(
              'flex items-center cursor-pointer text-xs font-medium px-3 py-1.5 rounded text-slate-800 dark:text-slate-100 hover:bg-slate-100 dark:hover:bg-slate-800 focus:bg-slate-100 dark:focus:bg-slate-800 transition-colors',
              option.destructive && 'text-rose-600 focus:text-rose-600'
            )}
          >
            {option.icon && <span className="mr-2 shrink-0">{option.icon}</span>}
            <span>{option.label}</span>
          </DropdownMenuItem>
        ))}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

export default GroupButton;
