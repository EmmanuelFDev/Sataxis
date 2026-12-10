import type { ReactNode } from "react";

export type ScrollMaskDirection = "vertical" | "horizontal" | "both";

export type ScrollMaskFadeEdges =
  | "start"
  | "end"
  | "both"
  | "top"
  | "bottom"
  | "left"
  | "right"
  | "none";

export interface ScrollMaskProps {
  /** Content to be scrolled inside the masked area */
  children: ReactNode;
  /** Scroll direction: 'vertical' (default), 'horizontal', or 'both' */
  direction?: ScrollMaskDirection;
  /** Which edges to fade: 'end' (default), 'start', 'both', 'none' or specific directional names */
  fadeEdges?: ScrollMaskFadeEdges;
  /** Fade gradient size (e.g. '6rem', '48px', 64). Defaults to '5rem' */
  fadeSize?: string | number;
  /** If true, dynamically adjusts fade edges based on scroll position (default true) */
  dynamic?: boolean;
  /** Hide native scrollbar while retaining scrollability (default true) */
  hideScrollbar?: boolean;
  /** Maximum height for vertical scroll (e.g. '300px', '24rem') */
  maxHeight?: string | number;
  /** Height for vertical scroll */
  height?: string | number;
  /** Maximum width for horizontal scroll */
  maxWidth?: string | number;
  /** Width for horizontal scroll */
  width?: string | number;
  /** Overscroll behavior: 'auto', 'contain', 'none' */
  overscroll?: "auto" | "contain" | "none";
  /** Optional custom container className */
  className?: string;
  /** Optional inner content wrapper className */
  contentClassName?: string;
  /** Optional inline styles */
  style?: React.CSSProperties;
  /** Optional ref forwarded to scroll container */
  containerRef?: React.RefObject<HTMLDivElement | null>;
  /** On scroll callback */
  onScroll?: (e: React.UIEvent<HTMLDivElement>) => void;
}
