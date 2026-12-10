import { cn } from "@/lib/utils";
import type { ReactNode } from "react";

export interface PageHeaderProps {
  eyebrow?: ReactNode;
  title?: ReactNode;
  description?: ReactNode;
  icon?: ReactNode;
  /** Controls whether the icon slot is rendered. Defaults to true. */
  withIcon?: boolean;
  actions?: ReactNode;
  className?: string;
  padding?: string;
  BorderBottom?: boolean;
}

export function PageHeader({
  eyebrow,
  title,
  description,
  icon,
  withIcon = true,
  actions,
  BorderBottom = true,
  padding = "pt-2 pb-0",
  className = "",
}: PageHeaderProps) {
  return (
    <section className={cn("pageHeader px-2", className, padding, BorderBottom && "border-b border-soft pb-4 mb-0")}>
      <div className="flex flex-col gap-2 min-w-0 flex-1">
        {eyebrow && <span className="eyebrow subtleEyebrow">{eyebrow}</span>}
        <div className="flex flex-col gap-2 w-full min-w-0">
          <div className="flex items-center gap-2 w-full min-w-0">
            {withIcon && icon && <span className="flex-shrink-0">{icon}</span>}
            <h1 className="text-md font-bold leading-none flex-1 min-w-0">{title}</h1>
          </div>
          {description && (
            <div className="description !text-md text-subtitle-color w-full min-w-0">
              {description}
            </div>
          )}
        </div>
      </div>
      {actions && <div className="shrink-0 flex items-center">{actions}</div>}
    </section>
  );
}
