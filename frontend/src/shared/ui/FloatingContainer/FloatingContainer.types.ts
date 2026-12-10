import type { CSSProperties, ReactNode } from "react";

export type FloatingPosition =
  | "top-left"
  | "top-right"
  | "bottom-left"
  | "bottom-right"
  | "top-center"
  | "bottom-center";

export interface FloatingContainerProps {
  /** The content to display in the floating corner */
  children: ReactNode;
  /** Corner/edge position (default: 'bottom-right') */
  position?: FloatingPosition;
  /** Controlled visibility (default: true) */
  open?: boolean;
  /** Custom z-index (default: 9999) */
  zIndex?: number;
  /** Offset spacing from the viewport edge in px (default: 24) */
  offset?: number | { x: number; y: number };
  /** Whether to animate entry and exit (default: true) */
  animate?: boolean;
  /** Additional wrapper className */
  className?: string;
  /** Custom inline style */
  style?: CSSProperties;
}
