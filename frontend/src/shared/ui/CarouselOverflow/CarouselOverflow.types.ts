import type { ReactNode, UIEvent } from "react";

export interface CarouselOverflowProps {
  /** The items/tabs to render inside the scrollable carousel */
  children: ReactNode | ReactNode[];
  /** Gap between children in px (default: 16) */
  gap?: number;
  /** Scroll distance on arrow click: number in px or 'auto' (default: 'auto') */
  scrollAmount?: number | "auto";
  /** Mask fade size at the edges (e.g. '3.5rem', '48px', 56). Default: '3.5rem' */
  fadeSize?: string | number;
  /** Hide native scrollbar (default: true) */
  hideScrollbar?: boolean;
  /** Whether to show navigation chevron arrows when overflowing (default: false) */
  showArrows?: boolean;
  /** Whether to wrap children in flex-shrink-0 divs (default: false for custom list elements) */
  wrapChildren?: boolean;
  /** Active element selector to auto-scroll into view (default: '.selected, [aria-selected="true"], .active') */
  activeSelector?: string;
  /** On scroll callback */
  onScroll?: (e: UIEvent<HTMLDivElement>) => void;
  /** Callback fired when scrolled near end */
  onNearEnd?: () => void;
  /** Custom wrapper className */
  className?: string;
  /** Custom container style */
  style?: React.CSSProperties;
}
