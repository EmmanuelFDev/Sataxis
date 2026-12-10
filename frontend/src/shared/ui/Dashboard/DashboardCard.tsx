import { cn } from "@/lib/utils";
import { cva, type VariantProps } from "class-variance-authority";
import { forwardRef, type HTMLAttributes } from "react";

const dashboardCardVariants = cva(
  "text-zinc-950 select-none transition-all",
  {
    variants: {
      variant: {
        /** Estilo Vercel clásico: fondo blanco/transparente con borde sutil */
        bordered: "rounded-xl border border-zinc-200/80 bg-white p-5 shadow-xs dark:border-zinc-800 dark:bg-zinc-950",
        /** Estilo Abierto / Borderless (Raycast/Vercel): sin fondo ni bordes pesados, máxima ligereza */
        open: "bg-transparent p-0",
        /** Estilo Panel sutil: fondo atenuado */
        muted: "rounded-xl bg-zinc-50/60 p-5 border border-zinc-100 /40 dark:border-zinc-800/80",
        /** Estilo Ghost con hover interactivo */
        ghost: "rounded-xl p-4 hover:bg-zinc-50/80 dark:hover:bg-zinc-900/50 transition-colors",
      },
    },
    defaultVariants: {
      variant: "bordered",
    },
  }
);

export interface DashboardCardProps
  extends HTMLAttributes<HTMLDivElement>,
  VariantProps<typeof dashboardCardVariants> { }

export const DashboardCard = forwardRef<HTMLDivElement, DashboardCardProps>(
  ({ className, variant, ...props }, ref) => (
    <div
      ref={ref}
      className={cn(dashboardCardVariants({ variant, className }))}
      {...props}
    />
  )
);
DashboardCard.displayName = "DashboardCard";

export const DashboardCardHeader = forwardRef<
  HTMLDivElement,
  HTMLAttributes<HTMLDivElement>
>(({ className, ...props }, ref) => (
  <div
    ref={ref}
    className={cn("flex items-start justify-between gap-2 pb-3", className)}
    {...props}
  />
));
DashboardCardHeader.displayName = "DashboardCardHeader";

export const DashboardCardTitle = forwardRef<
  HTMLHeadingElement,
  HTMLAttributes<HTMLHeadingElement>
>(({ className, ...props }, ref) => (
  <h3
    ref={ref}
    className={cn(
      "text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100 m-0",
      className
    )}
    {...props}
  />
));
DashboardCardTitle.displayName = "DashboardCardTitle";

export const DashboardCardDescription = forwardRef<
  HTMLParagraphElement,
  HTMLAttributes<HTMLParagraphElement>
>(({ className, ...props }, ref) => (
  <p
    ref={ref}
    className={cn("text-xs text-zinc-500 dark:text-zinc-400 m-0 mt-0.5 leading-relaxed", className)}
    {...props}
  />
));
DashboardCardDescription.displayName = "DashboardCardDescription";

export const DashboardCardAction = forwardRef<
  HTMLDivElement,
  HTMLAttributes<HTMLDivElement>
>(({ className, ...props }, ref) => (
  <div
    ref={ref}
    className={cn("flex items-center gap-1.5 shrink-0 text-zinc-400 dark:text-zinc-500", className)}
    {...props}
  />
));
DashboardCardAction.displayName = "DashboardCardAction";

export const DashboardCardContent = forwardRef<
  HTMLDivElement,
  HTMLAttributes<HTMLDivElement>
>(({ className, ...props }, ref) => (
  <div ref={ref} className={cn("space-y-3", className)} {...props} />
));
DashboardCardContent.displayName = "DashboardCardContent";

export const DashboardCardFooter = forwardRef<
  HTMLDivElement,
  HTMLAttributes<HTMLDivElement>
>(({ className, ...props }, ref) => (
  <div
    ref={ref}
    className={cn(
      "mt-4 pt-3 border-t border-zinc-100 dark:border-zinc-800 flex items-center justify-between text-xs text-zinc-500 dark:text-zinc-400",
      className
    )}
    {...props}
  />
));
DashboardCardFooter.displayName = "DashboardCardFooter";
