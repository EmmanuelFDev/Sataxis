import { cn } from "@/lib/utils";
import { ArrowUpRight } from "lucide-react";
import { type ReactNode } from "react";
import { Link } from "react-router-dom";

export interface QuickActionItem {
  id?: string;
  title: string;
  description?: string;
  icon?: ReactNode;
  to: string;
}

export interface QuickActionGridCardProps {
  title: string;
  description?: string;
  actions: QuickActionItem[];
  className?: string;
}

export function QuickActionGridCard({
  title,
  description,
  actions,
  className,
}: QuickActionGridCardProps) {
  return (
    <div
      className={cn(
        "flex flex-col justify-between rounded-xl border border-zinc-200/80 bg-white p-5 shadow-xs transition-all dark:border-zinc-800 dark:bg-zinc-950 select-none",
        className
      )}
    >
      {/* Header */}
      <div className="mb-3">
        <h3 className="text-sm font-semibold text-zinc-900 dark:text-zinc-100 m-0">
          {title}
        </h3>
        {description && (
          <p className="text-xs text-zinc-500 dark:text-zinc-400 m-0 mt-0.5">
            {description}
          </p>
        )}
      </div>

      {/* Grid of Actions */}
      <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
        {actions.map((act, idx) => (
          <Link
            key={act.id ?? idx}
            to={act.to}
            className="group flex items-start gap-3 p-3 rounded-lg border border-zinc-200/60 bg-zinc-50/40 hover:bg-zinc-50 hover:border-zinc-300 dark:border-zinc-800/80 /30 dark:hover:bg-zinc-900/70 transition-all no-underline text-inherit"
          >
            {act.icon && (
              <div className="w-8 h-8 rounded-lg bg-white  border border-zinc-200/80 dark:border-zinc-700 flex items-center justify-center shrink-0 text-zinc-600 dark:text-zinc-300 shadow-2xs group-hover:text-zinc-950 dark:group-hover:text-zinc-50 transition-colors">
                {act.icon}
              </div>
            )}
            <div className="flex-1 min-w-0">
              <div className="flex items-center justify-between gap-1">
                <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 truncate">
                  {act.title}
                </span>
                <ArrowUpRight className="w-3.5 h-3.5 text-zinc-400 opacity-0 group-hover:opacity-100 group-hover:translate-x-0.5 group-hover:-translate-y-0.5 transition-all shrink-0" />
              </div>
              {act.description && (
                <p className="text-[11px] text-zinc-500 dark:text-zinc-400 truncate m-0 mt-0.5">
                  {act.description}
                </p>
              )}
            </div>
          </Link>
        ))}
      </div>
    </div>
  );
}

export default QuickActionGridCard;
