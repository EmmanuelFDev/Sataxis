import * as React from "react"
import { Input as InputPrimitive } from "@base-ui/react/input"

import { cn } from "@/lib/utils"

export interface InputProps extends React.ComponentProps<"input"> {
  error?: boolean | string;
}

function Input({ className, type, error, ...props }: InputProps) {
  const hasError = Boolean(error) || props["aria-invalid"] === true || props["aria-invalid"] === "true";

  return (
    <InputPrimitive
      type={type}
      data-slot="input"
      aria-invalid={hasError ? true : undefined}
      className={cn(
        "!h-9 text-sm font-normal text-primary-color w-full min-w-0 !rounded-md !border !bg-white !px-2.5 !py-1 transition-[color,box-shadow] outline-none file:inline-flex file:h-6 file:border-0 file:bg-transparent file:text-xs file:font-medium file:text-foreground placeholder:text-muted-foreground focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:cursor-default disabled:opacity-60 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20",
        hasError
          ? "!border-red-500 focus-visible:!border-red-500 focus-visible:!ring-red-500/20"
          : "border-input-border-soft",
        className
      )}
      {...props}
    />
  )
}

export { Input }
