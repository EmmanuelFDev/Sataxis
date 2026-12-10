import type { HTMLAttributes, PropsWithChildren } from "react";

export type EntityTablePanelProps = PropsWithChildren<
  HTMLAttributes<HTMLElement> & {
    format?: "none" | "card";
  }

>;

export function EntityTablePanel({
  children,
  className = "",
  format = 'none',
  ...props
}: EntityTablePanelProps) {
  const classes = `${format === "card" ? "enterpriseCard" : "px-4"} ${className}`.trim();

  return (
    <section className={classes} {...props}>
      {children}
    </section>
  );
}
