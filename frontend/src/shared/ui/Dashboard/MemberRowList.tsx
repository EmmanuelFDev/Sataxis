import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { Plus } from "lucide-react";

export interface MemberRowItem {
  id: string | number;
  name: string;
  role?: string;
  avatarUrl?: string;
  initials?: string;
  tag?: string;
  tagTone?: string;
  statusDot?: "online" | "idle" | "offline";
  onClick?: () => void;
}

export interface MemberRowListProps {
  title?: string;
  count?: number | string;
  items: MemberRowItem[];
  onAddClick?: () => void;
  className?: string;
}

/**
 * MemberRowList: Lista de miembros, responsables o entidades estilo Linear/Conceptzilla.
 * Avatares compactos, dot de presencia, tipografía ponderada y tags unificados con DashboardTag.
 */
export function MemberRowList({
  title = "Responsables",
  count,
  items,
  onAddClick,
  className,
}: MemberRowListProps) {
  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className="flex items-center justify-between pb-2 mb-2 border-b border-zinc-100 dark:border-zinc-800 text-xs">
        <div className="flex items-center gap-1.5">
          <span className="font-semibold text-zinc-900 dark:text-zinc-100">
            {title}
          </span>
          {count !== undefined && (
            <span className="text-zinc-400 dark:text-zinc-500 font-normal">
              {count}
            </span>
          )}
        </div>

        <div className="flex items-center gap-1 text-zinc-400 dark:text-zinc-500">
          {onAddClick && (
            <button
              type="button"
              onClick={onAddClick}
              className="p-1 hover:text-zinc-900 dark:hover:text-zinc-100 rounded transition-colors cursor-pointer"
              title="Agregar"
            >
              <Plus className="w-3.5 h-3.5" />
            </button>
          )}
        </div>
      </div>

      {/* Rows */}
      <div className="flex flex-col divide-y divide-zinc-100/60 dark:divide-zinc-800/40">
        {items.map((item) => (
          <div
            key={item.id}
            onClick={item.onClick}
            className={cn(
              "flex items-center justify-between py-2 transition-colors",
              item.onClick &&
              "cursor-pointer hover:bg-zinc-50/50 dark:hover:bg-zinc-900/40 rounded-lg px-1.5 -mx-1.5"
            )}
          >
            {/* Avatar + Name + Subtitle */}
            <div className="flex items-center gap-2.5 min-w-0">
              <div className="relative shrink-0">
                {item.avatarUrl ? (
                  <img
                    src={item.avatarUrl}
                    alt={item.name}
                    className="w-7 h-7 rounded-full object-cover ring-1 ring-zinc-200/80 dark:ring-zinc-800"
                  />
                ) : (
                  <div className="w-7 h-7 rounded-full bg-zinc-200 dark:bg-zinc-700 text-zinc-700 dark:text-zinc-200 flex items-center justify-center text-[10px] font-semibold">
                    {item.initials ?? item.name.slice(0, 2).toUpperCase()}
                  </div>
                )}

                {item.statusDot && (
                  <span
                    className={cn(
                      "absolute -bottom-0.5 -right-0.5 w-2 h-2 rounded-full ring-2 ring-white dark:ring-zinc-950",
                      item.statusDot === "online" && "bg-emerald-500",
                      item.statusDot === "idle" && "bg-amber-500",
                      item.statusDot === "offline" && "bg-zinc-300"
                    )}
                  />
                )}
              </div>

              <div className="flex flex-col min-w-0">
                <span className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 truncate leading-tight">
                  {item.name}
                </span>
                {item.role && (
                  <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5">
                    {item.role}
                  </span>
                )}
              </div>
            </div>

            {/* Unified Tag Pill */}
            {item.tag && (
              <Pill
                variant="slate"
                type="bordered"
                showIcon={Boolean(item.tagTone)}
                glowColor={item.tagTone}
              >
                {item.tag}
              </Pill>
            )}
          </div>
        ))}
      </div>
    </div>
  );
}

export default MemberRowList;
