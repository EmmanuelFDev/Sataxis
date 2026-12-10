import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import { cn } from '@/lib/utils';
import { UiTooltip } from '@/components/tooltip/tooltip';
import React, { useEffect, useId, useState } from 'react';
import useEscapeKey from '@/shared/hooks/useEscapeKey';

interface Option {
  value: string | number | undefined;
  label: string;
  content?: React.ReactNode;
  tooltip?: React.ReactNode;
  disabled?: boolean;
}

interface CustomSelectProps {
  'aria-label'?: string;
  value: string | number | undefined;
  onChange: (event: React.ChangeEvent<HTMLSelectElement>) => void;
  onOpenChange?: (open: boolean) => void;
  onCloseAutoFocus?: React.ComponentProps<typeof SelectContent>['onCloseAutoFocus'];
  onBlur?: (event: any) => void;
  options: Option[];
  name: string;
  isLoading?: boolean;
  disabled?: boolean;
  className?: string;
  contentClassName?: string;
  error?: string | boolean | null;
  size?: 'sm' | 'md' | 'full';
  animateWidth?: boolean;
  placeholder?: string;
  id?: string;
  ariaLabel?: string;
}

const EMPTY_VALUE_SENTINEL = '__EMPTY_VALUE__';

function normalizeSelectValue(val: string | number | undefined | null): string {
  if (val === null || val === undefined || val === '') return EMPTY_VALUE_SENTINEL;
  return String(val);
}

function denormalizeSelectValue(val: string): string {
  if (val === EMPTY_VALUE_SENTINEL) return '';
  return val;
}

const CustomSelect: React.FC<CustomSelectProps> = ({
  value,
  onChange,
  onOpenChange,
  onCloseAutoFocus,
  onBlur,
  className = '',
  contentClassName,
  options = [],
  disabled = false,
  error,
  name,
  isLoading = false,
  size = 'full',
  animateWidth = false,
  placeholder = 'Seleccionar...',
  id,
  ariaLabel,
}) => {
  // Define size styles
  const sizeStyles = size === 'sm'
    ? 'h-[32px] text-xs px-2.5 py-1 gap-1.5 font-medium'
    : size === 'full'
      ? 'h-11 w-full text-sm px-3 py-2 gap-2'
      : 'h-10 text-sm px-3 py-1 gap-2';

  const handleValueChange = (newValue: string | null) => {
    if (newValue === null) return;
    const actualValue = denormalizeSelectValue(newValue);
    const syntheticEvent = {
      target: {
        value: actualValue,
        name: name,
        type: "select-one"
      },
      currentTarget: {
        value: actualValue,
        name: name,
        type: "select-one"
      },
      preventDefault: () => { },
      stopPropagation: () => { },
      persist: () => { },
      nativeEvent: {} as Event
    } as unknown as React.ChangeEvent<HTMLSelectElement>;

    onChange(syntheticEvent);
  };

  const hasEmptyOption = options.some(opt => opt.value === '' || opt.value === null || opt.value === undefined);
  const isValueUnset = value === null || value === undefined || value === '';

  const resolvedValue = isValueUnset
    ? (hasEmptyOption ? EMPTY_VALUE_SENTINEL : undefined)
    : String(value);

  const currentSelectedOption = options.find(opt => {
    if (isValueUnset) return opt.value === '' || opt.value === null || opt.value === undefined;
    return opt.value?.toString() === value?.toString();
  });
  const [cachedSelectedOption, setCachedSelectedOption] = useState<Option | undefined>();
  const selectedOption = currentSelectedOption ?? (
    !isValueUnset && normalizeSelectValue(cachedSelectedOption?.value) === resolvedValue
      ? cachedSelectedOption : undefined
  );
  useEffect(() => {
    if (currentSelectedOption) {
      setCachedSelectedOption(previous => previous && previous.value === currentSelectedOption.value
        && previous.label === currentSelectedOption.label && previous.disabled === currentSelectedOption.disabled
        ? previous : currentSelectedOption);
    } else if (isValueUnset) {
      setCachedSelectedOption(undefined);
    }
  }, [currentSelectedOption, isValueUnset]);
  const effectivePlaceholder = placeholder || options[0]?.label || 'Seleccionar...';
  const selectedLabel = selectedOption ? selectedOption.label : (effectivePlaceholder || '');
  const labelLength = Math.max(2, selectedLabel.length);
  const calculatedWidth = 46 + (labelLength * 8.5);

  const [open, setOpen] = useState(false);
  const selectId = useId();

  useEffect(() => {
    const handleCloseOthers = (e: Event) => {
      const customEvent = e as CustomEvent<{ id: string }>;
      if (customEvent.detail?.id !== selectId) {
        setOpen(false);
      }
    };
    window.addEventListener('sataxis-select-opened', handleCloseOthers);
    return () => window.removeEventListener('sataxis-select-opened', handleCloseOthers);
  }, [selectId]);

  const handleOpenChange = (newOpen: boolean) => {
    setOpen(newOpen);
    onOpenChange?.(newOpen);
    if (newOpen) {
      window.dispatchEvent(new CustomEvent('sataxis-select-opened', { detail: { id: selectId } }));
    }
  };
  useEscapeKey(() => handleOpenChange(false), open);

  if (isLoading) {
    return <div className="h-10 w-full rounded-lg animate-pulse bg-muted/20"></div>;
  }

  const selectTrigger = <SelectTrigger
    id={id}
    aria-label={ariaLabel}
    aria-invalid={Boolean(error)}
    onBlur={onBlur}
    className={cn(
      sizeStyles,
      "border !rounded-md transition-[color,box-shadow] outline-none focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)] text-left !text-primary-color !bg-white flex items-center justify-between w-full min-w-0 [&>span]:truncate",
      disabled ? "!opacity-60 cursor-default" : "",
      !isValueUnset && "[&>span]:!text-primary-color data-[placeholder]:!text-primary-color",
      error
        ? "!border-red-500 focus-visible:!border-red-500 focus-visible:!ring-red-500/20"
        : "border-input-border-soft focus-visible:border-input-border-soft",
      className
    )}
  >
    <SelectValue placeholder={effectivePlaceholder}>
      {selectedOption?.content ?? selectedLabel}
    </SelectValue>
  </SelectTrigger>;

  const containerContent = (
    <Select
      key={`${name}-${resolvedValue ?? 'unset'}-${selectedLabel}`}
      open={open}
      onOpenChange={handleOpenChange}
      value={resolvedValue}
      onValueChange={handleValueChange}
      disabled={disabled}
      name={name}
    >
      {selectTrigger}
      <SelectContent className={contentClassName} onCloseAutoFocus={onCloseAutoFocus}>
        {options.map((option, idx) => (
          <SelectItem key={`${option.value ?? 'empty'}-${idx}`} value={normalizeSelectValue(option.value)} disabled={option.disabled}>
            {option.tooltip ? <UiTooltip
              text={option.tooltip}
              interactive
              closeOnScroll={false}
              delay={150}
              side="right"
              align="start"
              triggerElement="span"
              triggerClassName="flex min-w-0 flex-1"
            >{option.content ?? option.label}</UiTooltip> : option.content ?? option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );

  return (
    animateWidth ? (
      <div
        className="relative transition-[width] duration-200 ease-out overflow-hidden"
        style={{ width: calculatedWidth }}
      >
        {containerContent}
      </div>
    ) : (
      <div className={size === 'full' ? 'relative w-full min-w-0' : size === 'sm' ? 'relative w-fit min-w-[54px]' : 'relative w-fit min-w-[70px]'}>
        {containerContent}
      </div>
    )
  );
};

export default CustomSelect;
