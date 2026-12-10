import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { UiTooltip } from "@/components/tooltip/tooltip";
import { useId, type ComponentProps, type MouseEvent, type ReactNode } from "react";
import type { ListSelectorItem } from "./ListSelector";
import { EntityListNavigationAction } from "@/shared/navigation/EntityListNavigationAction";

export interface SelectorItemRowProps {
  item: ListSelectorItem;
  isSelected?: boolean;
  marked?: boolean;
  disabled?: boolean;
  /** Impide modificar el ítem sin degradar su presentación ni bloquear su lectura. */
  readOnly?: boolean;
  onClick?: (e: MouseEvent<HTMLDivElement>) => void;
  onDoubleClick?: (e: MouseEvent<HTMLDivElement>) => void;
  /** Elemento de acción que maneja su propio clic. */
  action?: ReactNode;
  /** Indicador visual cuya pulsación selecciona la fila. */
  selectionIndicator?: ReactNode;
  /** Control interactivo situado antes del avatar, por ejemplo un checkbox de selección múltiple. */
  leadingControl?: ReactNode;
  /** Acción secundaria agnóstica (ej. Roles adicionales) colocada antes de action */
  secondaryAction?: ReactNode;
  /** Acciones que comparten el único menú contextual de la fila con los destinos de navegación. */
  menuActions?: readonly ReactNode[];
  /** Mantiene acciones de consulta explícitamente seguras cuando la fila no permite mutaciones. */
  allowMenuActionsWhenInactive?: boolean;
  /** Prioriza el indicador compacto cuando la fila tiene poco espacio horizontal. */
  compactStatus?: boolean;
  className?: string;
  /** Contenido personalizado para tooltip contextual al interactuar con la fila. */
  tooltipContent?: ReactNode;
  /** Delay en milisegundos antes de mostrar el tooltip (por defecto 300ms). */
  tooltipDelay?: number;
  tooltipSide?: ComponentProps<typeof UiTooltip>["side"];
  tooltipAlign?: ComponentProps<typeof UiTooltip>["align"];
  tooltipFollowCursor?: boolean;
  tooltipDisabled?: boolean;
}

/**
 * Common, highly reusable Item Row layout component for all selectors.
 * Handles Avatar, Primary Name, Secondary Subtitle, Badges, and Right Action slot.
 */
export function SelectorItemRow({
  item,
  isSelected = false,
  marked = false,
  disabled,
  readOnly = false,
  onClick,
  onDoubleClick,
  action,
  selectionIndicator,
  leadingControl,
  secondaryAction,
  menuActions,
  allowMenuActionsWhenInactive = false,
  compactStatus = false,
  className,
  tooltipContent,
  tooltipDelay = 400,
  tooltipSide = "right",
  tooltipAlign = "start",
  tooltipFollowCursor = false,
  tooltipDisabled = false,
}: SelectorItemRowProps) {
  const statusId = useId();
  const statusIndicator = compactStatus
    ? item.compactStatusIndicator ?? item.statusIndicator
    : item.statusIndicator;

  const isInactive = disabled || readOnly;
  // La selección es estado visual y semántico; no depende de que la fila sea interactiva.
  // Así, por ejemplo, un puesto principal sigue diferenciándose en modo consulta.
  const isSelectedOrMarked = marked || isSelected;
  const isPending = item.rowTone === "pending";
  const hasSelectionTone = isSelectedOrMarked && !isPending;
  const hasSelectionBorder = isSelectedOrMarked;
  const visibleMenuActions = isInactive && !allowMenuActionsWhenInactive ? [] : (menuActions ?? []);
  const navigationAction = (item.navigationTargets?.length || visibleMenuActions.length)
    ? <EntityListNavigationAction targets={item.navigationTargets} additionalActions={visibleMenuActions} />
    : null;
  const status = statusIndicator ?? (item.disabledReason && (
    <Pill variant="slate" type="muted" size="sm" showIcon={false}>
      {item.disabledReason}
    </Pill>
  ));

  const rowContent = (
    <div
      data-disabled={disabled || undefined}
      onClick={(e) => {
        if (isInactive) return;
        const hasSelection = Boolean(window.getSelection()?.toString().trim());
        if (hasSelection) return;
        onClick?.(e);
      }}
      onDoubleClick={isInactive ? undefined : onDoubleClick}
      onMouseDown={(e) => {
        if (e.shiftKey) {
          e.preventDefault();
        }
      }}
      className={cn(
        "selector-item-row group flex items-center justify-between w-full p-1.5 px-2.5 rounded-xl border border-soft transition-colors select-none shadow-2xs has-[:focus-visible]:ring-1 has-[:focus-visible]:ring-zinc-400",
        disabled
          ? "cursor-not-allowed bg-gray-50/70 shadow-none border-slate-200/80"
          : readOnly
            ? "bg-white cursor-default shadow-none"
            : isPending
              ? "person-assignment-row--deletion-pending opacity-90 cursor-pointer"
              : isSelectedOrMarked
                ? "cursor-pointer"
                : "bg-white cursor-pointer hover:border-zinc-300 hover:bg-zinc-50/50",
        hasSelectionTone && "selector-item-row--selected shadow-xs",
        item.rowTone === "danger" && "!border-red-500 bg-red-50/30",
        className
      )}
      style={{
        ...(hasSelectionBorder
          ? { borderColor: "var(--selector-item-selected-border)" }
          : {}),
        ...(hasSelectionTone
          ? {
            backgroundColor: "var(--selector-item-selected-bg)",
          }
          : {}),
      }}
    >
      {/* Left: Avatar + Text details */}
      <div
        role="option"
        aria-selected={isSelectedOrMarked}
        aria-disabled={isInactive || undefined}
        aria-describedby={status ? statusId : undefined}
        tabIndex={isInactive ? -1 : 0}
        onKeyDown={(event) => {
          if (isInactive || (event.key !== "Enter" && event.key !== " ")) return;
          event.preventDefault();
          event.currentTarget.click();
        }}
        className={cn(
          "flex items-center gap-2 flex-1 min-w-0 transition-opacity outline-none",
          disabled && "opacity-75",
        )}
      >
        {leadingControl && (
          <div
            className="shrink-0"
            onClick={(event) => event.stopPropagation()}
          >
            {leadingControl}
          </div>
        )}
        {item.avatarUrl ? (
          <img
            src={item.avatarUrl}
            alt={item.name}
            className="w-6 h-6 rounded-full object-cover border border-zinc-200 shrink-0 select-none"
          />
        ) : (
          <div
            className="w-6 h-6 rounded-full text-white shrink-0 overflow-hidden flex items-center justify-center bg-gray-800 shadow-2xs select-none"
          >
            <svg viewBox="0 0 24 24" className="w-full h-full select-none">
              <text
                x="50%"
                y="50%"
                dominantBaseline="central"
                textAnchor="middle"
                fontSize="11.5"
                fontWeight="600"
                fill="currentColor"
                fontFamily="inherit"
              >
                {item.name.charAt(0).toUpperCase()}
              </text>
            </svg>
          </div>
        )}


        <div className="flex flex-col min-w-0 select-text">
          <div className="flex items-center gap-1.5">
            <span className="text-xs font-semibold text-zinc-900 truncate select-text cursor-text">
              {item.name}
            </span>
            {item.isCurrentUser && (
              <span className="text-[10px] bg-zinc-200/80 text-zinc-700 px-1.5 py-0.5 rounded-md font-medium shrink-0 select-none">
                tú
              </span>
            )}
          </div>

          {item.secondaryText && (
            <span className="text-xs text-zinc-500 truncate select-text cursor-text">
              {item.secondaryText}
            </span>
          )}
        </div>
      </div>

      {/* Right Slot: reason + secondaryAction + action */}
      {(status || secondaryAction || navigationAction || action || selectionIndicator) && (
        <div className="flex min-w-0 max-w-[50%] shrink items-center gap-2">
          {status && <div id={statusId} className="min-w-0">{status}</div>}
          {secondaryAction && (
            <div
              className="shrink-0"
              onClick={(event) => event.stopPropagation()}
            >
              {secondaryAction}
            </div>
          )}
          {navigationAction && (
            <div
              className="shrink-0 pointer-events-auto"
              onClick={(event) => event.stopPropagation()}
            >
              {navigationAction}
            </div>
          )}
          {action && (
            <div
              className="shrink-0"
              onClick={(event) => event.stopPropagation()}
            >
              {action}
            </div>
          )}
          {selectionIndicator && (
            <div aria-hidden="true" data-slot="selector-row-indicator" className="shrink-0">
              {selectionIndicator}
            </div>
          )}
        </div>
      )}
    </div>
  );

  if (!tooltipContent) {
    return rowContent;
  }

  return (
    <UiTooltip
      text={tooltipContent}
      delay={tooltipDelay}
      variant="auto"
      side={tooltipSide}
      align={tooltipAlign}
      followCursor={tooltipFollowCursor}
      disabled={tooltipDisabled}
      triggerClassName="block w-full"
    >
      {rowContent}
    </UiTooltip>
  );
}
