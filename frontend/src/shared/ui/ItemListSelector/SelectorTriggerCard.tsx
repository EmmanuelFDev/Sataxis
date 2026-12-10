import { cn } from "@/lib/utils";
import { ListSelectorItem } from "./ListSelector";
import { Pill } from "../Pill/Pill";
import { FormLayout } from "@/shared/ui/FormLayout";
import { CarouselOverflow } from "@/shared/ui/CarouselOverflow";
import { OverflowItemListTooltip } from '@/shared/ui/OverflowItemListTooltip';

// ─── Icons ───────────────────────────────────────────────────────────────────
const ChevronRightIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="m9 18 6-6-6-6" />
  </svg>
);

// ─── Types ────────────────────────────────────────────────────────────────────
export interface SelectorTriggerCardProps {
  /** Card title, e.g. "Miembros del Equipo" */
  title: string;
  /** Optional subtitle replacing the automatic selection count. */
  subtitle?: React.ReactNode;
  /** Whether the field is required, showing an orange asterisk */
  required?: boolean;
  /** Icon node rendered in the left badge, e.g. <Users className="w-4 h-4" /> */
  icon: React.ReactNode;
  /** Optional interactive control rendered instead of the decorative icon badge. */
  leadingControl?: React.ReactNode;
  /** All currently selected items — used for preview chips and count */
  selectedItems: ListSelectorItem[];
  /** Maximum number of chips to show before the overflow pill (default: 3) */
  maxVisible?: number;
  /** Muestra los seleccionados en varias filas con sus nombres completos. */
  wrapPreview?: boolean;
  /** Text shown when there are no selected items */
  emptyText?: string;
  /** Label for the action button on the right (default: "Gestionar") */
  actionLabel?: string;
  /** When true, renders disabled state and prevents opening modal */
  disabled?: boolean;
  /** Marks the complete selector trigger as invalid. */
  invalid?: boolean;
  /** Optional row actions kept inside the canonical trigger header. */
  headerActions?: React.ReactNode;
  /** Hides the chip preview when the title already identifies the selected item. */
  hidePreview?: boolean;
  /** Extra class names for the outer card container */
  className?: string;
  /** Border treatment for the card (default: dashed). */
  borderStyle?: "dashed" | "solid";
  /** Places the compact selection preview beside the title instead of on a second row. */
  previewPlacement?: "below" | "inline";
}

/**
 * Reusable trigger card for ItemSelectionModal and DualSelectionModal.
 * Displays a title, icon, member chip preview (max N + overflow), and an action label.
 * Designed to be passed as the `trigger` prop to any selector modal.
 */
export function SelectorTriggerCard({
  title,
  subtitle,
  required = false,
  icon,
  leadingControl,
  selectedItems,
  maxVisible = 3,
  wrapPreview = false,
  emptyText = "Sin asignados — haz clic para agregar",
  actionLabel = "Gestionar",
  disabled = false,
  invalid = false,
  headerActions,
  hidePreview = false,
  className,
  borderStyle = "dashed",
  previewPlacement = "below",
}: SelectorTriggerCardProps) {
  const visibleItems = wrapPreview ? selectedItems : selectedItems.slice(0, maxVisible);
  const overflowCount = selectedItems.length - visibleItems.length;
  const countLabel =
    selectedItems.length === 0
      ? "Sin asignados"
      : selectedItems.length === 1
        ? "1 asignado"
        : `${selectedItems.length} asignados`;

  const preview = (
    <div className={cn("flex items-center gap-1.5 py-0.5", wrapPreview && "min-w-0 flex-wrap")}
      style={wrapPreview || previewPlacement === "inline" ? undefined : { width: "max-content", minWidth: "100%" }}>
      {visibleItems.map((member) => (
        <Pill
          key={member.id}
          variant="slate"
          type="item"
          size="sm"
          className={cn(
            "gap-1.5 font-medium",
            wrapPreview ? "min-w-0 max-w-full" : "shrink-0"
          )}
        >
          {member.avatarUrl ? (
            <img
              src={member.avatarUrl}
              alt={member.name}
              className="w-4 h-4 rounded-full object-cover shrink-0"
            />
          ) : (
            <div className="w-4 h-4 rounded-full bg-slate-800 text-white shrink-0 overflow-hidden flex items-center justify-center">
              <svg viewBox="0 0 16 16" className="w-full h-full select-none" aria-hidden="true">
                <text
                  x="50%"
                  y="50%"
                  dominantBaseline="central"
                  textAnchor="middle"
                  fontSize="9.5"
                  fontWeight="700"
                  fill="currentColor"
                  fontFamily="inherit"
                >
                  {member.name.charAt(0).toUpperCase()}
                </text>
              </svg>
            </div>
          )}
          <span className={wrapPreview ? "min-w-0 [overflow-wrap:anywhere]" : "truncate max-w-[120px]"}>{member.name}</span>
        </Pill>
      ))}

      {overflowCount > 0 && (
        <OverflowItemListTooltip
          items={selectedItems.map(item => item.name)}
          title="Asignados"
        >
          <Pill className="flex cursor-help items-center px-2.5 py-1 text-sm font-medium text-slate-500 bg-gray-100/60 rounded-xl shrink-0 whitespace-nowrap">
            +{overflowCount} más
          </Pill>
        </OverflowItemListTooltip>
      )}
    </div>
  );

  return (
    <div
      aria-invalid={invalid || undefined}
      data-selector-trigger-card=""
      tabIndex={invalid && !disabled ? -1 : undefined}
      className={cn(
        "w-full rounded-2xl border transition-colors p-4 flex flex-col gap-3 focus:outline-none focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)]",
        borderStyle === "solid" ? "border-solid" : "border-dashed",
        invalid
          ? "border-red-500 bg-red-50/30"
          : "border-gray-300 bg-zinc-50/50",
        disabled
          ? "opacity-60 cursor-not-allowed pointer-events-none"
          : invalid
            ? "hover:border-red-500 hover:bg-red-50/30 cursor-pointer group"
            : "hover:border-zinc-300/80 hover:bg-zinc-50 cursor-pointer group",
        className
      )}
    >
      {/* Header row: icon + title/count + action */}
      <div className={cn("flex items-center justify-between gap-2", wrapPreview && "flex-wrap")}>
        <div className={cn("flex min-w-0 items-center gap-2.5", wrapPreview && "flex-wrap")}>
          {/* Icon badge */}
          {leadingControl ?? (
            <div className="size-7 rounded-lg bg-blue-50 flex items-center justify-center shrink-0 text-blue-600">
              {icon}
            </div>
          )}

          {/* Title + count */}
          <div className={cn("shrink-0", wrapPreview && "min-w-0 [overflow-wrap:anywhere]")}>
            <FormLayout.Title>
              {title}
              {required && <span className="text-orange-500 ml-1 font-bold">*</span>}
            </FormLayout.Title>
            <p className="text-xs text-slate-500 m-0">{subtitle ?? countLabel}</p>
          </div>

          {previewPlacement === "inline" && !hidePreview && selectedItems.length > 0 && (
            <div className="min-w-0 overflow-hidden">{preview}</div>
          )}
        </div>

        <div className="flex items-center gap-2 shrink-0">
          {headerActions && (
            <div
              className="flex items-center gap-0.5"
              onClick={(event) => event.stopPropagation()}
            >
              {headerActions}
            </div>
          )}

          {/* Action label — pointer-events-none so the card click isn't swallowed */}
          <div className="flex items-center gap-1.5 text-xs font-medium text-slate-500 group-hover:text-slate-800 transition-colors pointer-events-none select-none">
            <span>{actionLabel}</span>
            <ChevronRightIcon className="w-3.5 h-3.5 opacity-60 group-hover:opacity-100 transition-opacity" />
          </div>
        </div>
      </div>

      {/* Preview row: chips or empty state */}
      {previewPlacement === "below" && !hidePreview && (selectedItems.length > 0 ? (wrapPreview ? preview : (
        <CarouselOverflow
          fadeSize="2rem"
          hideScrollbar={true}
          className="w-full"
        >
          {preview}
        </CarouselOverflow>
      )) : (
        <p className="text-xs text-placeholder-color italic m-0">{emptyText}</p>
      ))}
    </div>
  );
}
