import { useId, type ReactNode } from "react";
import { LayoutGroup, motion } from "framer-motion";
import { cn } from "@/lib/utils";
import type { PillFilterGroup, PillFilterOption } from "./PillGroup";
import { PillGroupOverflow } from "./PillGroupOverflow";

const INDICATOR_SPRING_TRANSITION = {
  type: "spring",
  stiffness: 420,
  damping: 28,
  mass: 0.8,
} as const;

export interface SegmentedPillGroupProps {
  groups: readonly PillFilterGroup[];
  className?: string;
  wrap?: boolean;
  maxVisible?: number;
  overflowIconOnly?: boolean;
  resolveLabel?: (option: PillFilterOption) => ReactNode;
}

interface SegmentedPillItemProps {
  option: PillFilterOption;
  label: ReactNode;
  isSelected: boolean;
  layoutId: string;
  onSelect: (value: string) => void;
}

function SegmentedActiveIndicator({ layoutId }: { layoutId: string }) {
  return (
    <motion.span
      layoutId={layoutId}
      aria-hidden="true"
      transition={INDICATOR_SPRING_TRANSITION}
      className="absolute inset-0 rounded-full bg-zinc-950 shadow-xs"
    />
  );
}

function SegmentedPillItem({
  option,
  label,
  isSelected,
  layoutId,
  onSelect,
}: SegmentedPillItemProps) {
  return (
    <button
      type="button"
      aria-pressed={isSelected}
      onClick={() => {
        onSelect(option.value);
        option.onClick?.();
      }}
      className={cn(
        "relative inline-flex shrink-0 cursor-pointer select-none items-center justify-center gap-1.5 whitespace-nowrap rounded-full border-0 bg-transparent px-4 py-1.5 text-sm font-medium outline-none transition-colors duration-150 focus-visible:ring-2 focus-visible:ring-zinc-900/20",
        isSelected
          ? "text-white"
          : "text-zinc-600 hover:text-zinc-900",
      )}
    >
      {isSelected && <SegmentedActiveIndicator layoutId={layoutId} />}
      <span className="relative z-10 inline-flex items-center gap-1.5">
        {option.icon && (
          <span className="inline-flex shrink-0 items-center">
            {option.icon}
          </span>
        )}
        <span>{label}</span>
      </span>
    </button>
  );
}

/**
 * Variante visual segmentada de PillGroup:
 * contenedor gris muted redondeado con pastilla negra animada (Framer Motion) para el ítem activo,
 * preservando maxVisible, overflow y buscador del contrato PillGroup.
 */
export function SegmentedPillGroup({
  groups,
  className,
  wrap = false,
  maxVisible = 3,
  overflowIconOnly = false,
  resolveLabel = (option) => option.label,
}: SegmentedPillGroupProps) {
  const instanceId = useId();

  return (
    <div className={cn("flex flex-wrap items-center gap-3", className)}>
      {groups.map((group) => {
        const indicatorLayoutId = `segmented-pill-${instanceId}-${group.id}`;
        const effectiveMaxVisible = group.maxVisible ?? maxVisible;
        const hasOverflow =
          typeof effectiveMaxVisible === "number" &&
          effectiveMaxVisible > 0 &&
          group.options.length > effectiveMaxVisible;

        const visibleOptions = hasOverflow
          ? group.options.slice(0, effectiveMaxVisible)
          : group.options;
        const overflowOptions = hasOverflow
          ? group.options.slice(effectiveMaxVisible)
          : [];

        return (
          <div
            key={group.id}
            role="group"
            aria-label={group.name ?? group.id}
            className="inline-flex max-w-full items-center gap-2"
          >
            {group.name && (
              <span className="shrink-0 text-sm font-light text-secondary-color">
                {group.name}
              </span>
            )}
            <LayoutGroup id={indicatorLayoutId}>
              <div
                className={cn(
                  "inline-flex items-center rounded-full bg-zinc-100 p-1",
                  wrap ? "flex-wrap" : "flex-nowrap overflow-x-auto",
                )}
              >
                {visibleOptions.map((option) => (
                  <SegmentedPillItem
                    key={option.value}
                    option={option}
                    label={resolveLabel(option)}
                    isSelected={option.value === group.value}
                    layoutId={indicatorLayoutId}
                    onSelect={(nextValue) => group.onChange?.(nextValue)}
                  />
                ))}
                {hasOverflow && (
                  <PillGroupOverflow
                    variant="segmented"
                    options={overflowOptions}
                    selectedValue={group.value}
                    onChange={group.onChange}
                    resolveLabel={resolveLabel}
                    iconOnly={group.overflowIconOnly ?? overflowIconOnly}
                    buscador={group.buscador}
                    searchValue={group.searchValue}
                    onSearchChange={group.onSearchChange}
                    searchPlaceholder={group.searchPlaceholder}
                    activeIndicator={<SegmentedActiveIndicator layoutId={indicatorLayoutId} />}
                  />
                )}
              </div>
            </LayoutGroup>
          </div>
        );
      })}
    </div>
  );
}
