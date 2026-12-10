import * as React from "react"

import { cn } from "@/lib/utils"

export interface TextareaProps extends React.ComponentProps<"textarea"> {
  error?: boolean | string;
}

function Textarea({ className, error, ...props }: TextareaProps) {
  const hasError = Boolean(error) || props["aria-invalid"] === true || props["aria-invalid"] === "true";

  return (
    <textarea
      data-slot="textarea"
      aria-invalid={hasError ? true : undefined}
      className={cn(
        "flex !min-h-[80px] w-full text-sm font-normal text-primary-color !rounded-md !border !bg-white !px-3 !py-2 shadow-none placeholder:text-muted-foreground focus-visible:outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:cursor-default disabled:opacity-60",
        hasError
          ? "!border-red-500 focus-visible:!border-red-500 focus-visible:!ring-red-500/20"
          : "border-input-border-soft",
        className
      )}
      {...props}
    />
  )
}

export { Textarea }
