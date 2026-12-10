import { useMemo, useState } from 'react';
import { Check, Funnel } from 'lucide-react';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { cn } from '@/lib/utils';

export interface DataTableGroupingOption<Value extends string = string> {
  value: Value;
  label: string;
  description?: string;
}

export interface DataTableGroupingControlProps<Value extends string = string> {
  value: Value;
  options: readonly DataTableGroupingOption<Value>[];
  onChange: (value: Value) => void;
}

export function DataTableGroupingControl<Value extends string>({
  value,
  options,
  onChange,
}: DataTableGroupingControlProps<Value>) {
  const [open, setOpen] = useState(false);
  const selectedOption = useMemo(
    () => options.find((option) => option.value === value),
    [options, value],
  );
  const isGrouped = value !== 'none';
  const tooltip = selectedOption ? `Agrupar: ${selectedOption.label}` : 'Configurar agrupación';

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <span className="relative inline-flex w-fit">
          <TooltipIconButton
            size="xs"
            tooltipText={tooltip}
            tooltipDisabled={open}
            tooltipSuppressAfterClick
            aria-pressed={isGrouped}
            className={cn(
              'text-secondary-color transition-all duration-150 hover:text-primary-color',
              isGrouped
                ? '!bg-primary/10 hover:!bg-primary/15'
                : '',
            )}
          >
            <Funnel
              className="size-4 shrink-0 text-secondary-color transition-colors group-hover:text-primary-color"
              aria-hidden="true"
            />
          </TooltipIconButton>
          {isGrouped && (
            <span
              data-testid="grouping-active-indicator"
              className="pointer-events-none absolute -right-0.5 -top-0.5 size-2 rounded-full bg-[var(--notification-indicator-color)]"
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
          <p className="text-xs font-semibold text-primary-color">Agrupar por</p>
          <p className="mt-0.5 text-[10px] text-secondary-color">Organiza visualmente las filas de la tabla.</p>
        </div>
        <div className="flex flex-col gap-0.5">
          {options.map((option) => {
            const selected = option.value === value;
            return (
              <button
                key={option.value}
                type="button"
                onClick={() => {
                  onChange(option.value);
                  setOpen(false);
                }}
                className={cn(
                  'flex w-full items-center justify-between gap-3 !rounded-lg px-2.5 py-2 text-left transition-colors',
                  selected
                    ? '!bg-muted text-primary-color'
                    : '!bg-transparent text-secondary-color hover:!bg-muted/70 hover:text-primary-color',
                )}
              >
                <span className="min-w-0">
                  <span className="block truncate text-xs font-medium">{option.label}</span>
                  {option.description && (
                    <span className="block truncate text-[10px] text-secondary-color">{option.description}</span>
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
