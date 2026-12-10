import React from "react"
import { Checkbox as CheckboxPrimitive } from "@base-ui/react/checkbox"

import { cn } from "@/lib/utils"
import { CheckIcon, MinusIcon } from "lucide-react"

function Checkbox({ className, ...props }: CheckboxPrimitive.Root.Props) {
  return (
    <CheckboxPrimitive.Root
      data-slot="checkbox"
      className={cn(
        "peer relative flex size-4 shrink-0 items-center justify-center rounded-[4px] border border-input shadow-xs transition-all outline-none group-has-disabled/field:opacity-50 after:absolute after:-inset-x-3 after:-inset-y-2 focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:cursor-not-allowed disabled:opacity-40 data-disabled:opacity-40 data-disabled:cursor-not-allowed data-disabled:bg-muted data-disabled:border-slate-200 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 aria-invalid:aria-checked:border-primary    data-checked:border-primary data-checked:bg-primary data-checked:text-primary-foreground dark:data-checked:bg-primary",
        className
      )}
      {...props}
    >
      <CheckboxPrimitive.Indicator
        data-slot="checkbox-indicator"
        className="flex items-center justify-center text-current transition-none size-full"
        render={(indicatorProps, state) => (
          <span
            {...indicatorProps}
            className={cn(
              "flex items-center justify-center text-current transition-none size-full",
              indicatorProps.className
            )}
          >
            {state.indeterminate ? (
              <MinusIcon className="size-3.5 stroke-[2.5]" />
            ) : (
              <CheckIcon className="size-3.5 stroke-[2.5]" />
            )}
          </span>
        )}
      />
    </CheckboxPrimitive.Root>
  )
}

export interface LabeledCheckboxProps extends CheckboxPrimitive.Root.Props {
  label: React.ReactNode;
  description?: React.ReactNode;
  wrapperClassName?: string;
  labelClassName?: string;
}

function LabeledCheckbox({
  id,
  label,
  description,
  disabled,
  className,
  wrapperClassName,
  labelClassName,
  ...props
}: LabeledCheckboxProps) {
  const generatedId = React.useId();
  const checkboxId = id || generatedId;

  return (
    <div
      className={cn(
        "flex items-center gap-2.5 select-none",
        disabled && "opacity-60 cursor-not-allowed",
        wrapperClassName
      )}
    >
      <Checkbox
        id={checkboxId}
        disabled={disabled}
        className={className}
        {...props}
      />
      <div className="flex flex-col gap-0.5 min-w-0">
        <label
          htmlFor={checkboxId}
          className={cn(
            "text-xs font-medium text-slate-800 leading-none cursor-pointer",
            disabled && "cursor-not-allowed text-slate-500",
            labelClassName
          )}
        >
          {label}
        </label>
        {description && (
          <p className="text-xs text-slate-500 leading-tight m-0">
            {description}
          </p>
        )}
      </div>
    </div>
  );
}

export { Checkbox, LabeledCheckbox }

