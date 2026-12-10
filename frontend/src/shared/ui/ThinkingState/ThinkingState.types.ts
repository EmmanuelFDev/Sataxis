import type { ReactNode } from "react";

export type ThinkingVariant = "Steps" | "Reasoning" | "Search" | "Coding" | string;

export interface ThinkingTraceRow {
  id?: string;
  primary: ReactNode;
  secondary?: ReactNode;
  mono?: boolean;
  add?: number;
  del?: number;
  href?: string;
  icon?: ReactNode;
  tone?: string;
  status?: "pending" | "running" | "done";
  onClick?: () => void;
}

export interface ThinkingVariantConfig {
  active: string;
  done: string;
  rows: ThinkingTraceRow[];
  query?: string;
  moreCount?: number;
}

export interface ThinkingStateProps {
  /** Variant preset or custom identifier ('Steps' | 'Reasoning' | 'Search' | 'Coding') */
  variant?: ThinkingVariant;
  /** Custom label when the agent is working */
  activeLabel?: string;
  /** Custom label when the trace has settled/finished */
  doneLabel?: string;
  /** Search query or description header */
  query?: string;
  /** Custom list of trace rows */
  rows?: ThinkingTraceRow[];
  /** Delay in milliseconds between fulfilling each row sequentially (default: 650) */
  rowDelayMs?: number;
  /** Initial delay before starting sequential fulfillment (default: 450) */
  initialDelayMs?: number;
  /** Whether to automatically animate row fulfillment sequentially on mount (default: true) */
  autoAnimate?: boolean;
  /** Custom timing stages in ms */
  stages?: number[];
  /** Controlled expansion state */
  expanded?: boolean;
  /** Default initial expansion state */
  defaultExpanded?: boolean;
  /** Whether to automatically collapse when animation completes (default false: remains open) */
  collapseOnComplete?: boolean;
  /** Callback on expansion toggle */
  onExpandedChange?: (expanded: boolean) => void;
  /** Callback when all rows are fulfilled */
  onComplete?: () => void;
  /** Whether the trace is currently actively running (overrides automatic timer if provided) */
  isWorking?: boolean;
  /** Selected tool for Coding variant */
  selectedTool?: string | null;
  /** Callback when a tool or row is selected */
  onToolSelect?: (tool: string | null) => void;
  /** Callback when a row is clicked */
  onRowClick?: (row: ThinkingTraceRow, index: number) => void;
  /** Reset key to restart the animation sequence */
  resetKey?: string | number;
  /** Optional container className */
  className?: string;
  /** Optional container inline style */
  style?: React.CSSProperties;
  /** Maximum height for the expandable rows only; the header remains fixed. */
  contentMaxHeight?: string | number;
}
