import type { HTMLAttributes, PropsWithChildren } from "react";
import { cn } from "@/lib/utils";

export type PageContainerProps = PropsWithChildren<
  HTMLAttributes<HTMLDivElement>
>;

export function PageContainer({
  children,
  className = "",
  ...props
}: PageContainerProps) {
  const classes = cn(
    "pageContainer flex flex-col gap-2 pl-2 pr-2 px-2 pt-2 h-full flex-1 min-h-0",
    className
  );

  return (
    <div className={classes} {...props}>
      {children}
    </div>
  );
}
