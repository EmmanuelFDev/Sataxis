import type { ReactNode } from "react";
import { cn } from "@/lib/utils";

export interface SegmentedControlItem<T extends string = string> {
  id: T;
  label: ReactNode;
  icon?: ReactNode;
  badge?: ReactNode;
  disabled?: boolean;
}

export interface SegmentedControlProps<T extends string = string> {
  items: SegmentedControlItem<T>[];
  value: T;
  onChange: (value: T) => void;
  variant?: "segmented" | "pills";
  size?: "xs" | "sm" | "default";
  fullWidth?: boolean;
  className?: string;
  ariaLabel?: string;
}

const CONTAINER_SIZES = {
  xs: "h-7 p-0.5",
  sm: "h-8 p-0.5",
  default: "h-9 p-1",
};

const SIZE_STYLES = {
  xs: "px-2 text-[11px]",
  sm: "px-3 text-xs",
  default: "px-3.5 text-xs",
};

/**
 * SegmentedControl: Selector compacto con variante segmentada o con píldoras independientes.
 * La variante `pills` reutiliza el patrón canónico de filtros de la aplicación.
 */
export function SegmentedControl<T extends string = string>({
  items,
  value,
  onChange,
  variant = "segmented",
  size = "sm",
  fullWidth = true,
  className,
  ariaLabel,
}: SegmentedControlProps<T>) {
  const usesPills = variant === "pills";

  return (
    <div
      className={cn(
        "inline-flex gap-1 font-medium select-none",
        usesPills
          ? "items-center"
          : "items-stretch rounded-lg bg-zinc-100 /80",
        !usesPills && CONTAINER_SIZES[size],
        fullWidth && "w-full",
        className
      )}
      role="tablist"
      aria-label={ariaLabel}
    >
      {items.map((item) => {
        const isActive = item.id === value;

        return (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={isActive}
            disabled={item.disabled}
            onClick={() => onChange(item.id)}
            className={cn(
              "flex items-center justify-center gap-1.5 cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed leading-none",
              fullWidth ? "flex-1 text-center" : "shrink-0",
              usesPills
                ? ["pillFilterOption font-normal", isActive && "isSelected"]
                : [
                  "rounded-md transition-all duration-150",
                  SIZE_STYLES[size],
                  isActive
                    ? "bg-white dark:bg-zinc-950 text-zinc-900 dark:text-zinc-100 shadow-2xs font-semibold"
                    : "text-zinc-600 dark:text-zinc-400 hover:text-zinc-900 dark:hover:text-zinc-200",
                ]
            )}
          >
            {item.icon && <span className="shrink-0 [&_svg]:size-3.5">{item.icon}</span>}
            <span className="leading-none">{item.label}</span>
            {item.badge}
          </button>
        );
      })}
    </div>
  );
}

export default SegmentedControl;
