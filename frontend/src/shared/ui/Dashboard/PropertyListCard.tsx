import { cn } from "@/lib/utils";
import { Subtitle, Title } from "@/shared/ui/Typography";
import { ChevronRight } from "lucide-react";
import { type ReactNode } from "react";

export interface PropertyItem {
  id?: string | number;
  label: string;
  value: ReactNode;
  icon?: ReactNode;
  to?: string;
  onClick?: () => void;
}

export interface PropertyListCardProps {
  title?: ReactNode;
  subtitle?: ReactNode;
  items: PropertyItem[];
  variant?: "panel" | "open";
  className?: string;
}

/**
 * PropertyListCard: Lista de propiedades y metadatos estilo Linear (Sidebar / Inspector).
 * Espaciado refinado, iconos monocromáticos y separadores horizontales sutiles.
 */
export function PropertyListCard({
  title,
  subtitle,
  items,
  variant = "panel",
  className,
}: PropertyListCardProps) {
  return (
    <div
      className={cn(
        "flex flex-col select-none text-primary-color",
        variant === "panel" &&
        "rounded-2xl border border-zinc-200/70 bg-white p-5 dark:border-zinc-800/80 /40",
        variant === "open" && "bg-transparent py-0",
        className
      )}
    >
      {(title || subtitle) && (
        <div className="flex items-center justify-between pb-1.5 mb-1">
          <div className="flex items-center gap-1.5 min-w-0">
            {typeof title === "string" ? <Title>{title}</Title> : title}
          </div>
          {subtitle && (
            <div>
              {typeof subtitle === "string" ? <Subtitle size="xs">{subtitle}</Subtitle> : subtitle}
            </div>
          )}
        </div>
      )}

      <div className="flex flex-col gap-1 pt-1">
        {items.map((item, idx) => {
          const isInteractive = Boolean(item.to || item.onClick);

          return (
            <div
              key={item.id ?? idx}
              onClick={item.onClick}
              className={cn(
                "flex items-center justify-between py-1.5 text-xs transition-colors",
                isInteractive && "cursor-pointer group hover:bg-zinc-100/60 dark:hover:bg-zinc-800/60 px-1.5 rounded-md"
              )}
            >
              {/* Left: Icon + Label */}
              <div className="flex items-center gap-2.5 text-zinc-500 dark:text-zinc-400 min-w-0">
                {item.icon && (
                  <span className="shrink-0 text-zinc-400 dark:text-zinc-500 [&_svg]:size-3.5">
                    {item.icon}
                  </span>
                )}
                <span className="font-medium truncate">{item.label}</span>
              </div>

              {/* Right: Value + Chevron */}
              <div className="flex items-center gap-1.5 shrink-0 text-zinc-900 dark:text-zinc-100 font-medium">
                {item.value}
                {isInteractive && (
                  <ChevronRight className="w-3.5 h-3.5 text-zinc-400 group-hover:translate-x-0.5 transition-transform" />
                )}
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}

export default PropertyListCard;
