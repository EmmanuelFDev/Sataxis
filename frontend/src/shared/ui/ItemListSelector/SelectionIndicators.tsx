import { cn } from "@/lib/utils";
import type { SVGProps } from "react";

export type IndicatorColor =
  | "default"
  | "primary"
  | "indigo"
  | "blue"
  | "emerald"
  | "violet"
  | "rose"
  | "amber";

const COLOR_MAP = {
  radio: {
    default: "text-gray-900",
    primary: "text-primary-color",
    indigo: "text-indigo-600",
    blue: "text-blue-600",
    emerald: "text-emerald-600",
    violet: "text-violet-600",
    rose: "text-rose-600",
    amber: "text-amber-600",
  },
  checkbox: {
    default: "bg-gray-900 border-slate-900 text-white shadow-2xs",
    primary: "bg-primary border-primary text-white shadow-2xs",
    indigo: "bg-indigo-600 border-indigo-600 text-white shadow-2xs",
    blue: "bg-blue-600 border-blue-600 text-white shadow-2xs",
    emerald: "bg-emerald-600 border-emerald-600 text-white shadow-2xs",
    violet: "bg-violet-600 border-violet-600 text-white shadow-2xs",
    rose: "bg-rose-600 border-rose-600 text-white shadow-2xs",
    amber: "bg-amber-600 border-amber-600 text-white shadow-2xs",
  },
};

export interface RadioIndicatorProps {
  isSelected: boolean;
  /** Color semántico o predefinido (ej. 'blue', 'indigo', 'emerald', 'default') */
  color?: IndicatorColor;
  className?: string;
  /** Clases CSS cuando está seleccionado (ej. 'text-blue-600' o 'fill-blue-600 stroke-blue-600') */
  selectedClassName?: string;
  unselectedClassName?: string;
  dotClassName?: string;
  disabled?: boolean;
  readOnly?: boolean;
}

export interface CheckboxIndicatorProps {
  isSelected: boolean;
  /** Color semántico o predefinido (ej. 'blue', 'indigo', 'emerald', 'default') */
  color?: IndicatorColor;
  className?: string;
  /** Clases CSS cuando está seleccionado (ej. 'bg-blue-600 border-blue-600') */
  selectedClassName?: string;
  unselectedClassName?: string;
  checkClassName?: string;
  disabled?: boolean;
  readOnly?: boolean;
}

export interface SelectionIndicatorProps {
  mode?: "single" | "multiple";
  isSelected: boolean;
  color?: IndicatorColor;
  className?: string;
  selectedClassName?: string;
  unselectedClassName?: string;
  disabled?: boolean;
  readOnly?: boolean;
}

const CheckIcon = (props: SVGProps<SVGSVGElement>) => (
  <svg
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeLinecap="round"
    strokeLinejoin="round"
    {...props}
  >
    <path d="M20 6 9 17l-5-5" />
  </svg>
);

/**
 * Indicador visual circular tipo Radio.
 * Soporta prop `color` ('blue', 'indigo', 'emerald', etc.) o `selectedClassName` ('text-blue-600', 'fill-blue-600 stroke-blue-600').
 * Ofrece feedback visual desactivado/grisáceo claro cuando `disabled` o `readOnly` está activo.
 */
export function RadioIndicator({
  isSelected,
  color = "default",
  className,
  selectedClassName,
  unselectedClassName,
  dotClassName,
  disabled = false,
  readOnly = false,
}: RadioIndicatorProps) {
  const isInactive = disabled || readOnly;

  return (
    <svg
      viewBox="0 0 16 16"
      className={cn("size-4 shrink-0 transition-colors", className)}
      fill="none"
    >
      {isSelected ? (
        <>
          <circle
            cx="8"
            cy="8"
            r="7.25"
            strokeWidth="1.5"
            className={cn(
              isInactive
                ? "fill-zinc-300 stroke-zinc-300"
                : cn("fill-current stroke-current shadow-2xs", selectedClassName || COLOR_MAP.radio[color] || COLOR_MAP.radio.default)
            )}
          />
          <circle cx="8" cy="8" r="2.5" className={isInactive ? "fill-white" : (dotClassName || "fill-white")} />
        </>
      ) : (
        <circle
          cx="8"
          cy="8"
          r="6.75"
          strokeWidth="1.5"
          className={cn(
            "transition-colors",
            isInactive
              ? "fill-zinc-100 stroke-zinc-200"
              : (unselectedClassName || "fill-white stroke-zinc-300 group-hover:stroke-zinc-400")
          )}
        />
      )}
    </svg>
  );
}

/**
 * Indicador visual cuadrado con tilde tipo Checkbox.
 * Soporta prop `color` ('blue', 'indigo', 'emerald', etc.) o `selectedClassName` ('bg-blue-600 border-blue-600').
 * Ofrece feedback visual desactivado/grisáceo puro (zinc) cuando `disabled` o `readOnly` está activo.
 */
export function CheckboxIndicator({
  isSelected,
  color = "default",
  className,
  selectedClassName,
  unselectedClassName,
  checkClassName,
  disabled = false,
  readOnly = false,
}: CheckboxIndicatorProps) {
  const isInactive = disabled || readOnly;

  const resolvedSelectedClass = isInactive
    ? "bg-zinc-300 border-zinc-300 text-white shadow-none"
    : (selectedClassName || COLOR_MAP.checkbox[color] || COLOR_MAP.checkbox.default);

  const resolvedUnselectedClass = isInactive
    ? "border-zinc-200 bg-zinc-100 text-transparent shadow-none"
    : (unselectedClassName || "border-zinc-300 group-hover:border-zinc-400 bg-white");

  const resolvedCheckClass = cn("w-3.5 h-3.5 stroke-[3]", checkClassName);

  return (
    <div
      className={cn(
        "w-5 h-5 rounded-md flex items-center justify-center border transition-all shrink-0",
        isSelected ? resolvedSelectedClass : resolvedUnselectedClass,
        className
      )}
    >
      {isSelected && <CheckIcon className={resolvedCheckClass} />}
    </div>
  );
}

/**
 * Selector unificado que conmuta automáticamente entre Radio y Checkbox
 * según el modo de selección ('single' o 'multiple').
 */
export function SelectionIndicator({
  mode = "multiple",
  isSelected,
  color = "default",
  className,
  selectedClassName,
  unselectedClassName,
  disabled = false,
  readOnly = false,
}: SelectionIndicatorProps) {
  if (mode === "single") {
    return (
      <RadioIndicator
        isSelected={isSelected}
        color={color}
        className={className}
        selectedClassName={selectedClassName}
        unselectedClassName={unselectedClassName}
        disabled={disabled}
        readOnly={readOnly}
      />
    );
  }

  return (
    <CheckboxIndicator
      isSelected={isSelected}
      color={color}
      className={className}
      selectedClassName={selectedClassName}
      unselectedClassName={unselectedClassName}
      disabled={disabled}
      readOnly={readOnly}
    />
  );
}
