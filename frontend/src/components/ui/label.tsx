import * as React from "react"

import { cn } from "@/lib/utils"

function Label({ className, required, ...props }: React.ComponentProps<"label"> & { required?: boolean }) {
  return (
    <div className="flex gap-2">
      <label
        data-slot="label"
        className={cn(
          "flex items-center gap-2 text-sm leading-none font-medium select-none group-data-[disabled=true]:pointer-events-none group-data-[disabled=true]:opacity-50 peer-disabled:cursor-default peer-disabled:opacity-50",
          className
        )}
        {...props}
      />
      {required ? <span className="text-orange-500 font-bold">*</span> :
        <span className="opacity-0" aria-hidden="true">*</span>}

    </div>
  )
}

export { Label }
