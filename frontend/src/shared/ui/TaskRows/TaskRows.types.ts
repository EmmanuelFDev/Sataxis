import type { ReactNode } from "react";

export type TaskRowStatus = "pending" | "running" | "loading" | "done" | "failed";

export interface TaskRowDetail {
  label: string;
  meta: string | ReactNode;
}

export interface TaskRowItem {
  key: string;
  label: string;
  amount?: string;
  status?: TaskRowStatus;
  badge?: ReactNode;
  pill?: ReactNode;
  details?: TaskRowDetail[];
  onRetry?: () => void;
}

export interface TaskRowsProps {
  /** Display variant: 'Capsules' (pill cards) or 'List' (flush bordered list) */
  variant?: "Capsules" | "List";
  /** Task rows list */
  rows?: TaskRowItem[];
  /** Custom step interval ticks for automatic progress simulation */
  intervals?: number[];
  /** If false, does not auto-simulate ticks */
  autoAnimate?: boolean;
  /** Controlled open state for each row key */
  openRows?: Record<string, boolean>;
  /** Default open state for each row key */
  defaultOpenRows?: Record<string, boolean>;
  /** Callback when a row is toggled */
  onToggleRow?: (key: string, nextOpen: boolean) => void;
  /** Key to reset animation sequence */
  resetKey?: string | number;
  /** Optional container className */
  className?: string;
  /** Optional container inline style */
  style?: React.CSSProperties;
}
