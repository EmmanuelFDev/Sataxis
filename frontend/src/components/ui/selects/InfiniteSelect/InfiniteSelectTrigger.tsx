import * as React from "react";
import * as SelectPrimitive from "@radix-ui/react-select";
import { ChevronDown } from "lucide-react";
import { cn } from "@/lib/utils";

import { useInfiniteSelectContext } from "./context";

export interface InfiniteSelectTriggerProps extends React.ComponentPropsWithoutRef<typeof SelectPrimitive.Trigger> {
  placeholder?: string;
  hasError?: boolean;
}

export const InfiniteSelectTrigger = React.forwardRef<
  React.ElementRef<typeof SelectPrimitive.Trigger>,
  InfiniteSelectTriggerProps
>(({ className, placeholder = "Seleccionar...", hasError = false, ...props }, ref) => {
  const { selectedLabel } = useInfiniteSelectContext();
  return (
    <SelectPrimitive.Trigger
      ref={ref}
      aria-invalid={hasError ? true : undefined}
      className={cn(
        "flex h-9 w-full text-sm font-normal items-center justify-between gap-1.5 !rounded-md !border !border-solid bg-background py-2 pr-2 pl-2.5 whitespace-nowrap transition-[color,box-shadow] outline-none focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)] disabled:cursor-default disabled:bg-muted/30 disabled:text-foreground data-[placeholder]:text-muted-foreground [&_svg]:pointer-events-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-4",
        hasError
          ? "!border-red-500 focus-visible:!border-red-500 focus-visible:!ring-red-500/20"
          : "border-input-border-soft focus-visible:border-input-border-soft",
        className
      )}
      {...props}
    >
      {selectedLabel ? (
        <span className="truncate select-none">{selectedLabel}</span>
      ) : (
        <SelectPrimitive.Value placeholder={placeholder} />
      )}
      <SelectPrimitive.Icon asChild>
        <ChevronDown className="pointer-events-none size-4 text-muted-foreground opacity-50" />
      </SelectPrimitive.Icon>
    </SelectPrimitive.Trigger>
  );
});
InfiniteSelectTrigger.displayName = "InfiniteSelectTrigger";

export default InfiniteSelectTrigger;
