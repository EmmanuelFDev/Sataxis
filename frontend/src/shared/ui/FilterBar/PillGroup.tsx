import type { ReactNode } from "react";
import { PillGroupOverflow } from "./PillGroupOverflow";
import { SegmentedPillGroup } from "./SegmentedPillGroup";

export interface PillFilterOption {
  label: ReactNode;
  value: string;
  icon?: ReactNode;
  iconOnly?: boolean;
  description?: ReactNode;
  onClick?: () => void;
}

export interface PillFilterGroup {
  id: string;
  name?: string;
  options: readonly PillFilterOption[];
  value: string;
  onChange?: (value: string) => void;
  maxVisible?: number;
  overflowIconOnly?: boolean;
  /** Agrega un buscador fijo sobre las opciones del menú desbordado. */
  buscador?: boolean;
  /** Valor controlado para búsquedas remotas. */
  searchValue?: string;
  /** Recibe la búsqueda para consultar opciones en backend. Sin callback, filtra localmente. */
  onSearchChange?: (value: string) => void;
  searchPlaceholder?: string;
}

export type PillGroupVariant = "default" | "segmented";

export interface PillGroupProps {
  groups: PillFilterGroup | readonly PillFilterGroup[];
  className?: string;
  variant?: PillGroupVariant;
  minimal?: boolean;
  layout?: "flex" | "grid";
  columns?: number | string;
  gap?: string;
  maxVisible?: number;
  overflowIconOnly?: boolean;
  wrap?: boolean;
}

export const PILL_GROUP_BASE_LABELS = {
  all: "Todos",
  active: "Activos",
  inactive: "Inactivos",
} as const;

/** Mantiene iguales las etiquetas base de todos los PillGroup, sin alterar estados específicos. */
export function resolvePillFilterOptionLabel(option: PillFilterOption): ReactNode {
  if (typeof option.label !== "string") return option.label;

  switch (option.value.trim().toLocaleLowerCase("es-AR")) {
    case "all":
      return PILL_GROUP_BASE_LABELS.all;
    case "active":
    case "activo":
      return PILL_GROUP_BASE_LABELS.active;
    case "inactive":
    case "inactivo":
      return PILL_GROUP_BASE_LABELS.inactive;
    default:
      return option.label;
  }
}

function getGridColumnsClass(columns?: number | string): string {
  if (typeof columns === "number" && columns > 0) {
    switch (columns) {
      case 1:
        return "grid-cols-1";
      case 2:
        return "grid-cols-1 sm:grid-cols-2";
      case 3:
        return "grid-cols-1 sm:grid-cols-2 md:grid-cols-3";
      case 4:
        return "grid-cols-1 sm:grid-cols-2 md:grid-cols-4";
      default:
        return `grid-cols-1 sm:grid-cols-2 md:grid-cols-${columns}`;
    }
  }
  return "grid-cols-[repeat(auto-fit,minmax(max-content,1fr))]";
}

export function PillGroup({
  groups,
  className = "",
  variant = "default",
  minimal = false,
  layout = "flex",
  columns,
  gap = "gap-x-1 gap-y-0.5",
  maxVisible = 3,
  overflowIconOnly = false,
  wrap = true,
}: PillGroupProps) {
  const resolvedGroups = (Array.isArray(groups) ? groups : [groups]) as readonly PillFilterGroup[];

  if (variant === "segmented") {
    return (
      <SegmentedPillGroup
        groups={resolvedGroups}
        className={className}
        wrap={wrap}
        maxVisible={maxVisible}
        overflowIconOnly={overflowIconOnly}
        resolveLabel={resolvePillFilterOptionLabel}
      />
    );
  }

  const isGrid = layout === "grid" || columns !== undefined;

  return (
    <div className={`PillGroup ${wrap ? "w-full" : "w-auto shrink-0"} ${isGrid ? "PillGroupGrid" : ""} ${className}`.trim()}>
      {resolvedGroups.map((group) => {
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
            className={`pillFilterGroup flex items-start gap-2 ${wrap ? "w-full" : "w-auto shrink-0"}`}
          >
            {group.name && (
              <span className="text-secondary-color text-sm font-light shrink-0 pt-1">
                {group.name}
              </span>
            )}
            <div
              className={
                isGrid
                  ? `pillFilterOptions grid ${getGridColumnsClass(columns)} ${gap} w-full flex-1`
                  : `pillFilterOptions flex ${wrap ? "flex-wrap" : "!flex-nowrap shrink-0"} items-center ${gap} ${wrap ? "flex-1" : ""}`
              }
              style={
                isGrid && typeof columns === "string"
                  ? { gridTemplateColumns: columns }
                  : undefined
              }
            >
              {visibleOptions.map((option, index) => {
                const isSelected = option.value === group.value;
                const optionLabel = resolvePillFilterOptionLabel(option);
                return (
                  <button
                    key={index}
                    type="button"
                    onClick={() => {
                      group.onChange?.(option.value);
                      option.onClick?.();
                    }}
                    className={`pillFilterOption inline-flex items-center gap-1.5 shrink-0 ${isSelected ? " isSelected" : ""
                      } ${minimal
                        ? "bg-transparent border-transparent hover:bg-[var(--background-muted)] font-light"
                        : "font-normal"
                      } truncate cursor-pointer`}
                  >
                    {option.icon && (
                      <span className="pillFilterIcon inline-flex items-center shrink-0">
                        {option.icon}
                      </span>
                    )}
                    <span>{optionLabel}</span>
                  </button>
                );
              })}
              {hasOverflow && (
                <PillGroupOverflow
                  options={overflowOptions}
                  selectedValue={group.value}
                  onChange={group.onChange}
                  resolveLabel={resolvePillFilterOptionLabel}
                  minimal={minimal}
                  iconOnly={group.overflowIconOnly ?? overflowIconOnly}
                  buscador={group.buscador}
                  searchValue={group.searchValue}
                  onSearchChange={group.onSearchChange}
                  searchPlaceholder={group.searchPlaceholder}
                />
              )}
            </div>
          </div>
        );
      })}
    </div>
  );
}

export default PillGroup;
