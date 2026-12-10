import React, { forwardRef, useId } from 'react';
import { Loader2 } from 'lucide-react';
import { cn } from '@/lib/utils';

export interface SwitchProps extends Omit<React.ButtonHTMLAttributes<HTMLButtonElement>, 'onChange' | 'value'> {
  /** Estado de activación del switch */
  checked?: boolean;
  /** Estado de activación por defecto para modo no controlado */
  defaultChecked?: boolean;
  /** Callback al cambiar el estado */
  onCheckedChange?: (checked: boolean) => void;
  /** Tamaño del switch */
  size?: 'sm' | 'md' | 'lg';
  /** Etiqueta descriptiva */
  label?: React.ReactNode;
  /** Subtítulo o texto secundario */
  description?: React.ReactNode;
  /** Posición de la etiqueta respecto al control */
  labelPosition?: 'left' | 'right';
  /** Si se encuentra en estado de carga */
  loading?: boolean;
}

/**
 * Switch Toggle estilo iOS / Enterprise.
 * Diseñado con tokens de diseño del sistema SATAxis, micro-animaciones y accesibilidad completa.
 */
export const Switch = forwardRef<HTMLButtonElement, SwitchProps>(
  (
    {
      checked: controlledChecked,
      defaultChecked = false,
      onCheckedChange,
      size = 'md',
      label,
      description,
      labelPosition = 'right',
      disabled = false,
      loading = false,
      className,
      id: customId,
      ...props
    },
    ref
  ) => {
    const autoId = useId();
    const id = customId || autoId;
    const isControlled = controlledChecked !== undefined;
    const [uncontrolledChecked, setUncontrolledChecked] = React.useState(defaultChecked);
    const isChecked = isControlled ? controlledChecked : uncontrolledChecked;

    const handleToggle = (e: React.MouseEvent<HTMLButtonElement>) => {
      if (disabled || loading) return;
      const nextChecked = !isChecked;
      if (!isControlled) {
        setUncontrolledChecked(nextChecked);
      }
      onCheckedChange?.(nextChecked);
      props.onClick?.(e);
    };

    const handleKeyDown = (e: React.KeyboardEvent<HTMLButtonElement>) => {
      if (disabled || loading) return;
      if (e.key === ' ' || e.key === 'Enter') {
        e.preventDefault();
        const nextChecked = !isChecked;
        if (!isControlled) {
          setUncontrolledChecked(nextChecked);
        }
        onCheckedChange?.(nextChecked);
      }
      props.onKeyDown?.(e);
    };

    const trackSizeClasses = {
      sm: 'h-4 w-7 p-0.5',
      md: 'h-5 w-9 p-0.5',
      lg: 'h-6 w-11 p-0.5',
    }[size];

    const thumbSizeClasses = {
      sm: 'size-3',
      md: 'size-4',
      lg: 'size-5',
    }[size];

    const thumbTranslateClasses = {
      sm: isChecked ? 'translate-x-3' : 'translate-x-0',
      md: isChecked ? 'translate-x-4' : 'translate-x-0',
      lg: isChecked ? 'translate-x-5' : 'translate-x-0',
    }[size];

    const switchNode = (
      <button
        type="button"
        role="switch"
        aria-checked={isChecked}
        id={id}
        ref={ref}
        disabled={disabled || loading}
        onClick={handleToggle}
        onKeyDown={handleKeyDown}
        className={cn(
          'inline-flex shrink-0 cursor-pointer items-center rounded-full transition-colors duration-200 ease-in-out',
          'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-zinc-900 dark:focus-visible:ring-zinc-100',
          isChecked
            ? 'bg-zinc-900 dark:bg-zinc-100'
            : 'bg-zinc-200  border border-transparent dark:border-zinc-700',
          (disabled || loading) && 'opacity-50 cursor-not-allowed',
          trackSizeClasses,
          className
        )}
        {...props}
      >
        <span
          className={cn(
            'pointer-events-none flex items-center justify-center rounded-full bg-white  shadow-sm transition-transform duration-200 ease-in-out',
            thumbSizeClasses,
            thumbTranslateClasses
          )}
        >
          {loading && (
            <Loader2
              className={cn(
                'animate-spin text-zinc-600 dark:text-zinc-300',
                size === 'sm' ? 'size-2' : size === 'md' ? 'size-2.5' : 'size-3'
              )}
            />
          )}
        </span>
      </button>
    );

    if (!label && !description) {
      return switchNode;
    }

    const labelContent = (
      <div className="flex flex-col select-none cursor-pointer" onClick={() => !disabled && !loading && onCheckedChange?.(!isChecked)}>
        {label && (
          <label
            htmlFor={id}
            className={cn(
              'text-xs font-semibold text-primary-color leading-tight cursor-pointer',
              disabled && 'opacity-60 cursor-not-allowed'
            )}
          >
            {label}
          </label>
        )}
        {description && (
          <span className={cn('text-[11px] text-secondary-color leading-tight mt-0.5', disabled && 'opacity-60')}>
            {description}
          </span>
        )}
      </div>
    );

    return (
      <div
        className={cn(
          'flex items-center gap-2.5',
          labelPosition === 'left' ? 'flex-row-reverse justify-between w-full' : 'flex-row'
        )}
      >
        {switchNode}
        {labelContent}
      </div>
    );
  }
);

Switch.displayName = 'Switch';
