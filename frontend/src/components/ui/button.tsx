import { Button as ButtonPrimitive } from "@base-ui/react/button"
import { cva, type VariantProps } from "class-variance-authority"

import { cn } from "@/lib/utils"

const buttonVariants = cva(
  "inline-flex squircle squircle-button items-center justify-center gap-2 whitespace-nowrap text-sm font-medium transition-all focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-slate-900 focus-visible:ring-offset-2 disabled:pointer-events-none disabled:opacity-50 [&_svg]:pointer-events-none [&_svg]:size-4 [&_svg]:shrink-0",
  {
    variants: {
      variant: {
        default: "btn-primary-custom text-white",
        primary: "btn-primary-custom text-white",
        destructive: "bg-rose-500 text-white hover:bg-rose-400 shadow-2xs",
        destructive2: "bg-rose-100 text-rose-700/80 hover:bg-rose-200 shadow-2xs",
        outline: "btn-outline-custom !border !border-soft  bg-transparent  text-primary-color hover:bg-zinc-50 shadow-none",
        pressed: "bg-muted border border-slate-300 text-slate-900 shadow-inner",
        secondary: "bg-muted text-zinc-800 hover:bg-zinc-200/80 border border-zinc-200/80",
        ghost: "text-secondary-color hover:bg-[var(--background-muted)] hover:text-primary-color !bg-transparent",
        transparent: "bg-transparent border-none text-secondary-color hover:text-primary-color cursor-pointer transition-colors shadow-none",
        noStyle: "",
        link: "!p-0 px-0 text-blue-600 underline-offset-4 hover:underline",
      },
      size: {
        default: "h-9 px-4 text-xs font-semibold",
        xs: "h-7 px-2.5 text-xs font-medium",
        sm: "h-8 px-3.5 text-xs font-semibold",
        sm2: "h-[34px] px-3.5 text-xs font-semibold",
        md: "h-9 px-4 text-xs font-semibold",
        lg: "h-11 px-6 text-sm font-semibold",
        icon: "h-9 w-9 p-0",
      },
    },
    defaultVariants: {
      variant: "default",
      size: "default",
    },
  }
)

function Button({
  className,
  variant = "default",
  size = "default",
  ...props
}: ButtonPrimitive.Props & VariantProps<typeof buttonVariants>) {
  return (
    <ButtonPrimitive
      data-slot="button"
      className={cn(buttonVariants({ variant, size, className }))}
      {...props}
    />
  )
}

export { Button, buttonVariants }
