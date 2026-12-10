import type { ReactNode } from "react";
import { UiTooltip } from "@/components/tooltip/tooltip";
import "./Pill.css";

export type PillVariant = "default" | "slate" | "emerald" | "amber" | "rose" | "blue" | "purple" | "transparent";
export type PillType = "regular" | "ghost" | "clear" | "muted" | "bordered" | "item";
export type PillSize = "xs" | "sm" | "md" | "lg";

export interface PillProps {
  children: ReactNode;
  variant?: PillVariant;
  type?: PillType;
  size?: PillSize;
  glowColor?: string;
  className?: string;
  showIcon?: boolean;
  title?: string;
  tooltipTriggerClassName?: string;
}

const glowColorMap: Record<string, string> = {
  success: "#10b981",
  green: "#10b981",
  emerald: "#10b981",
  danger: "#ef4444",
  red: "#ef4444",
  rose: "#f43f5e",
  warning: "#f59e0b",
  amber: "#f59e0b",
  yellow: "#eab308",
  info: "#3b82f6",
  primary: "#3b82f6",
  blue: "#3b82f6",
  indigo: "#6366f1",
  purple: "#a855f7",
  neutral: "#64748b",
  slate: "#64748b",
  gray: "#94a3b8",
  zinc: "#a1a1aa",
};

export function Pill({
  children,
  showIcon = false,
  variant = "default",
  type = "muted",
  size,
  glowColor,
  className = "",
  title,
  tooltipTriggerClassName,
}: PillProps) {
  const resolvedGlow = glowColor ? (glowColorMap[glowColor] || glowColor) : null;
  const resolvedVariant = variant === "default" ? "slate" : variant;
  const sizeClass = size
    ? {
      xs: "px-2 py-[2.5px] text-[11.5px] leading-none",
      sm: "px-2.5 py-[3px] text-[12.5px] leading-none",
      md: "px-3 py-1 text-xs leading-none",
      lg: "px-3.5 py-1.5 text-sm leading-none",
    }[size]
    : "";

  const pill = (
    <span
      className={`sharedPill sharedPill-${type} sharedPill-${resolvedVariant} ${sizeClass} ${className}`.trim()}
    >
      {resolvedGlow && showIcon && (
        <span className="sharedPillIcon" aria-hidden="true">
          <span
            className="sharedPillGlow"
            style={{ backgroundColor: resolvedGlow }}
          />
        </span>
      )}
      {children}
    </span>
  );

  if (title) {
    return (
      <UiTooltip
        text={title}
        side="top"
        triggerClassName={tooltipTriggerClassName ?? "inline-flex min-w-0 max-w-full"}
      >
        {pill}
      </UiTooltip>
    );
  }

  return pill;
}
