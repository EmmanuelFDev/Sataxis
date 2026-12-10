import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { ArrowUpRight } from "lucide-react";
import { forwardRef, useMemo, type ReactNode } from "react";
import { Link } from "react-router-dom";

export type AvatarTone = "orange" | "blue" | "emerald" | "purple" | "zinc";

export interface DashboardListItemProps {
  id?: string | number;
  /** Avatar con foto, iniciales y dot de presencia, o boolean (true) para generarlo automáticamente desde el título */
  avatar?:
  | boolean
  | {
    src?: string;
    initials?: string;
    tone?: AvatarTone;
    dot?: "online" | "idle" | "offline" | "error" | "warning";
  };
  /** Icono contextual alternativo al avatar */
  icon?: ReactNode;
  /** Título principal (ej. nombre, ID de tarea, nombre de servicio) */
  title: ReactNode;
  /** Subtítulo o descripción secundaria (ej. rol, última sincronización, autor) */
  subtitle?: ReactNode;
  /** Badge o tag de estado */
  tag?: string;
  tagTone?: string;
  /** Badge numérico o custom slot derecho */
  rightSlot?: ReactNode;
  /** Enlace de navegación opcional */
  to?: string;
  /** Estado opcional para React Router */
  state?: unknown;
  /** Callback de click */
  onClick?: () => void;
  /** Estado seleccionado / activo */
  selected?: boolean;
  className?: string;
}

const AVATAR_TONES: Record<AvatarTone, string> = {
  orange: "bg-amber-500 text-white dark:bg-amber-600",
  blue: "bg-blue-600 text-white dark:bg-blue-500",
  emerald: "bg-emerald-600 text-white dark:bg-emerald-500",
  purple: "bg-purple-600 text-white dark:bg-purple-500",
  zinc: "bg-zinc-200 text-zinc-700 dark:bg-zinc-700 dark:text-zinc-200",
};

const DETERMINISTIC_TONES: AvatarTone[] = [
  "blue",
  "purple",
  "emerald",
  "orange",
];

function getInitialsFromTitle(title: ReactNode): string {
  if (typeof title !== "string") return "•";
  const clean = title.trim();
  if (!clean) return "•";
  const parts = clean.split(/\s+/);
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

function getDeterministicTone(text: string): AvatarTone {
  let hash = 0;
  for (let i = 0; i < text.length; i++) {
    hash = text.charCodeAt(i) + ((hash << 5) - hash);
  }
  const index = Math.abs(hash) % DETERMINISTIC_TONES.length;
  return DETERMINISTIC_TONES[index];
}

/**
 * DashboardListItem: Fila de lista unificada y minimalista (estilo Linear).
 * Mismo patrón visual, espaciado uniforme y hover suave en todos los listados del sistema.
 */
export const DashboardListItem = forwardRef<HTMLDivElement, DashboardListItemProps>(
  (
    {
      avatar,
      icon,
      title,
      subtitle,
      tag,
      tagTone,
      rightSlot,
      to,
      state,
      onClick,
      selected = false,
      className,
    },
    ref
  ) => {
    const isInteractive = Boolean(to || onClick);
    const ItemRoot = to ? Link : "div";
    const interactiveProps = to ? { to, state } : { onClick };

    const avatarConfig = useMemo(() => {
      if (!avatar) return null;
      const titleStr = typeof title === "string" ? title : "";
      const baseInitials = getInitialsFromTitle(title);
      const baseTone = titleStr ? getDeterministicTone(titleStr) : ("zinc" as AvatarTone);

      if (typeof avatar === "object") {
        return {
          src: avatar.src,
          initials: avatar.initials ?? (avatar.src ? undefined : baseInitials),
          tone: avatar.tone ?? baseTone,
          dot: avatar.dot,
        };
      }

      return {
        initials: baseInitials,
        tone: baseTone,
      };
    }, [avatar, title]);

    return (
      <ItemRoot
        {...(interactiveProps as any)}
        className={cn(
          "group flex items-center justify-between gap-3 px-2.5 py-2 rounded-lg transition-all duration-150 select-none box-border no-underline text-inherit",
          isInteractive &&
          "cursor-pointer hover:bg-zinc-100/80 dark:hover:bg-zinc-800/60 active:bg-zinc-200/60 dark:active:bg-zinc-800/90",
          selected && "bg-zinc-100/90 /80 font-medium",
          className
        )}
      >
        {/* Left: Avatar/Icon + Title + Subtitle */}
        <div ref={ref} className="flex items-center gap-3 min-w-0 flex-1">
          {avatarConfig && (
            <div className="relative shrink-0">
              {avatarConfig.src ? (
                <img
                  src={avatarConfig.src}
                  alt=""
                  className="w-7 h-7 rounded-full object-cover ring-1 ring-zinc-200/80 dark:ring-zinc-800"
                />
              ) : (
                <div
                  className={cn(
                    "w-7 h-7 rounded-full flex items-center justify-center text-[10px] font-bold shadow-2xs",
                    AVATAR_TONES[avatarConfig.tone ?? "zinc"]
                  )}
                >
                  {avatarConfig.initials ?? "•"}
                </div>
              )}

              {avatarConfig.dot && (
                <span
                  className={cn(
                    "absolute -bottom-0.5 -right-0.5 w-2 h-2 rounded-full ring-2 ring-white dark:ring-zinc-950",
                    avatarConfig.dot === "online" && "bg-emerald-500",
                    avatarConfig.dot === "idle" && "bg-amber-500",
                    avatarConfig.dot === "offline" && "bg-zinc-300 dark:bg-zinc-600",
                    avatarConfig.dot === "error" && "bg-rose-500",
                    avatarConfig.dot === "warning" && "bg-amber-500"
                  )}
                />
              )}
            </div>
          )}

          {icon && !avatar && (
            <div className="w-7 h-7 rounded-lg bg-zinc-100 /90 text-zinc-600 dark:text-zinc-300 flex items-center justify-center shrink-0 [&_svg]:size-3.5 transition-transform group-hover:scale-105">
              {icon}
            </div>
          )}

          {/* Title and Subtitle */}
          <div className="flex flex-col min-w-0 flex-1">
            <div className="flex items-center gap-2">
              <span className="text-xs font-semibold text-primary-color dark:text-zinc-100 truncate transition-colors leading-tight">
                {title}
              </span>
            </div>
            {subtitle && (
              <span className="text-[11px] text-zinc-400 dark:text-zinc-500 truncate mt-0.5 leading-tight">
                {subtitle}
              </span>
            )}
          </div>
        </div>

        {/* Right: Tag + RightSlot + Arrow */}
        <div className="flex items-center gap-2 shrink-0">
          {tag && (
            <Pill
              variant={
                tagTone === "success"
                  ? "emerald"
                  : tagTone === "warning"
                    ? "amber"
                    : tagTone === "danger"
                      ? "rose"
                      : tagTone === "info"
                        ? "blue"
                        : ((tagTone as any) ?? "slate")
              }
              type="muted"
              size="xs"
              showIcon={true}
              glowColor={
                tagTone === "success"
                  ? "emerald"
                  : tagTone === "warning"
                    ? "amber"
                    : tagTone === "danger"
                      ? "rose"
                      : tagTone === "info"
                        ? "blue"
                        : ((tagTone as any) ?? "slate")
              }
            >
              {tag}
            </Pill>
          )}
          {rightSlot}
          {to && (
            <ArrowUpRight className="w-3.5 h-3.5 text-zinc-400 opacity-0 group-hover:opacity-100 group-hover:translate-x-0.5 group-hover:-translate-y-0.5 transition-all" />
          )}
        </div>
      </ItemRoot>
    );
  }
);
DashboardListItem.displayName = "DashboardListItem";

export default DashboardListItem;
