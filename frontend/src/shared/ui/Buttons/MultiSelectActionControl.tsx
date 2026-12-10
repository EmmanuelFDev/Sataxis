import { useMemo, useState } from 'react';
import { Check, ListChecks } from 'lucide-react';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { cn } from '@/lib/utils';

export interface MultiSelectActionOption<Value extends string = string> {
  value: Value;
  label: string;
  description?: string;
}

export interface MultiSelectActionControlProps<Value extends string = string> {
  value: Value | null;
  options: readonly MultiSelectActionOption<Value>[];
  onChange: (value: Value | null) => void;
}

/** Activa la selección múltiple y fija las acciones disponibles para ella. */
export function MultiSelectActionControl<Value extends string>({
  value,
  options,
  onChange,
}: MultiSelectActionControlProps<Value>) {
  const [open, setOpen] = useState(false);
  const selectedOption = useMemo(
    () => options.find((option) => option.value === value),
    [options, value],
  );
  const active = value !== null;
  const tooltip = selectedOption
    ? `Selección múltiple: ${selectedOption.label}`
    : 'Configurar selección múltiple';

  const select = (nextValue: Value | null) => {
    onChange(nextValue);
    setOpen(false);
  };

  const optionClassName = (selected: boolean) => cn(
    'flex w-full items-center justify-between gap-3 !rounded-lg px-2.5 py-2 text-left transition-colors',
    selected
      ? '!bg-muted text-primary-color'
      : '!bg-transparent text-secondary-color hover:!bg-muted/70 hover:text-primary-color',
  );

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <span className="relative inline-flex w-fit">
          <TooltipIconButton
            size="xs"
            tooltipText={tooltip}
            tooltipDisabled={open}
            tooltipSuppressAfterClick
            aria-pressed={active}
            className={cn(
              'transition-all duration-150',
              active
                ? '!bg-primary/10 text-primary-color hover:!bg-primary/15'
                : 'text-secondary-color hover:text-primary-color',
            )}
          >
            <ListChecks
              className={cn(
                'size-4 shrink-0 transition-colors',
                active ? 'text-primary-color' : 'text-secondary-color group-hover:text-primary-color',
              )}
              aria-hidden="true"
            />
          </TooltipIconButton>
          {active && (
            <span
              data-testid="multi-selection-active-indicator"
              className="pointer-events-none absolute -right-0.5 -top-0.5 size-2 rounded-full bg-blue-600 ring-2 ring-white dark:ring-zinc-900"
              aria-hidden="true"
            />
          )}
        </span>
      </PopoverTrigger>
      <PopoverContent
        align="end"
        sideOffset={6}
        className="w-64 rounded-xl border border-soft bg-white p-2 shadow-xl dark:bg-zinc-900"
      >
        <div className="px-2 pb-2 pt-1">
          <p className="text-xs font-semibold text-primary-color">Selección múltiple</p>
          <p className="mt-0.5 text-[10px] text-secondary-color">
            Elegí qué acciones estarán disponibles al seleccionar filas.
          </p>
        </div>
        <div className="flex flex-col gap-0.5">
          <button type="button" onClick={() => select(null)} className={optionClassName(!active)}>
            <span className="min-w-0">
              <span className="block truncate text-xs font-medium">Desactivada</span>
              <span className="block truncate text-[10px] text-secondary-color">
                Oculta la selección de filas.
              </span>
            </span>
            {!active && <Check className="size-3.5 shrink-0" aria-hidden="true" />}
          </button>
          {options.map((option) => {
            const selected = option.value === value;
            return (
              <button
                key={option.value}
                type="button"
                onClick={() => select(option.value)}
                className={optionClassName(selected)}
              >
                <span className="min-w-0">
                  <span className="block truncate text-xs font-medium">{option.label}</span>
                  {option.description && (
                    <span className="block truncate text-[10px] text-secondary-color">
                      {option.description}
                    </span>
                  )}
                </span>
                {selected && <Check className="size-3.5 shrink-0" aria-hidden="true" />}
              </button>
            );
          })}
        </div>
      </PopoverContent>
    </Popover>
  );
}
