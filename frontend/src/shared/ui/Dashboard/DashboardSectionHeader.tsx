import { cn } from "@/lib/utils";
import { Subtitle, Title } from "@/shared/ui/Typography";
import { ChevronDown } from "lucide-react";
import type { ReactNode } from "react";

export interface DashboardSectionHeaderProps {
  title: ReactNode;
  description?: ReactNode;
  meta?: ReactNode;
  actions?: ReactNode;
  collapsible?: boolean;
  expanded?: boolean;
  onToggle?: () => void;
  className?: string;
}

/**
 * Encabezado agnóstico para secciones del dashboard.
 * Mantiene tipografía, altura, espaciado y alineación consistentes entre widgets.
 */
export function DashboardSectionHeader({
  title,
  description,
  meta,
  actions,
  collapsible = false,
  expanded = true,
  onToggle,
  className,
}: DashboardSectionHeaderProps) {
  const titleRow = (
    <>
      <Title as="h3" className="tracking-tight">
        {title}
      </Title>
      {meta}
      {collapsible && (
        <ChevronDown
          aria-hidden="true"
          className={cn(
            "h-3.5 w-3.5 text-zinc-400 transition-transform duration-200 group-hover:text-primary-color dark:text-zinc-500",
            !expanded && "-rotate-90",
          )}
        />
      )}
    </>
  );

  return (
    <div
      className={cn(
        "mb-3 flex min-h-[32px] items-center justify-between gap-2 ",
        className,
      )}
    >
      <div className="min-w-0 flex flex-col justify-center">
        {collapsible ? (
          <button
            type="button"
            className="group flex h-6 cursor-pointer select-none items-center gap-2 text-left transition-colors"
            aria-expanded={expanded}
            onClick={onToggle}
          >
            {titleRow}
          </button>
        ) : (
          <div className="flex h-6 items-center gap-2">{titleRow}</div>
        )}

        {description && (
          <Subtitle as="div" className="leading-relaxed">
            {description}
          </Subtitle>
        )}
      </div>

      {actions && (
        <div className="flex h-6 shrink-0 items-center gap-2">{actions}</div>
      )}
    </div>
  );
}

export default DashboardSectionHeader;
