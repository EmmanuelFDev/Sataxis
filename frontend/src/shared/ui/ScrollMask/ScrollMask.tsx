import React, {
  useCallback,
  useEffect,
  useRef,
  useState,
} from "react";
import "./ScrollMask.css";
import type { ScrollMaskProps } from "./ScrollMask.types";

function formatSize(val: string | number | undefined): string {
  if (val === undefined) return "5rem";
  if (typeof val === "number") return `${val}px`;
  return val;
}

export function ScrollMask({
  children,
  direction = "vertical",
  fadeEdges = "end",
  fadeSize = "5rem",
  dynamic = true,
  hideScrollbar = true,
  maxHeight,
  height,
  maxWidth,
  width,
  overscroll = "contain",
  className = "",
  contentClassName = "",
  style,
  containerRef: externalContainerRef,
  onScroll: externalOnScroll,
}: ScrollMaskProps) {
  const localContainerRef = useRef<HTMLDivElement>(null);
  const container = externalContainerRef || localContainerRef;

  const [scrollState, setScrollState] = useState({
    canScrollTop: false,
    canScrollBottom: false,
    canScrollLeft: false,
    canScrollRight: false,
  });

  const checkScroll = useCallback(() => {
    const el = container.current;
    if (!el) return;

    const {
      scrollTop,
      scrollHeight,
      clientHeight,
      scrollLeft,
      scrollWidth,
      clientWidth,
    } = el;

    const threshold = 4;
    const canScrollTop = scrollTop > threshold;
    const canScrollBottom =
      scrollHeight > clientHeight &&
      scrollTop + clientHeight < scrollHeight - threshold;

    const canScrollLeft = scrollLeft > threshold;
    const canScrollRight =
      scrollWidth > clientWidth &&
      scrollLeft + clientWidth < scrollWidth - threshold;

    setScrollState((prev) => {
      if (
        prev.canScrollTop === canScrollTop &&
        prev.canScrollBottom === canScrollBottom &&
        prev.canScrollLeft === canScrollLeft &&
        prev.canScrollRight === canScrollRight
      ) {
        return prev;
      }
      return {
        canScrollTop,
        canScrollBottom,
        canScrollLeft,
        canScrollRight,
      };
    });
  }, [container]);

  useEffect(() => {
    const el = container.current;
    if (!el) return;

    checkScroll();

    if (typeof ResizeObserver === "undefined") return;

    const resizeObserver = new ResizeObserver(() => {
      checkScroll();
    });
    resizeObserver.observe(el);

    if (el.firstElementChild) {
      resizeObserver.observe(el.firstElementChild);
    }

    return () => {
      resizeObserver.disconnect();
    };
  }, [checkScroll, container]);

  const handleScroll = (e: React.UIEvent<HTMLDivElement>) => {
    if (dynamic) {
      checkScroll();
    }
    externalOnScroll?.(e);
  };

  const size = formatSize(fadeSize);

  // Compute active fade directions
  const isVertical = direction === "vertical" || direction === "both";
  const isHorizontal = direction === "horizontal" || direction === "both";

  const requestedTop =
    fadeEdges === "start" ||
    fadeEdges === "both" ||
    fadeEdges === "top";
  const requestedBottom =
    fadeEdges === "end" ||
    fadeEdges === "both" ||
    fadeEdges === "bottom";

  const requestedLeft =
    fadeEdges === "start" ||
    fadeEdges === "both" ||
    fadeEdges === "left";
  const requestedRight =
    fadeEdges === "end" ||
    fadeEdges === "both" ||
    fadeEdges === "right";

  const fadeTop = isVertical && (dynamic ? scrollState.canScrollTop : requestedTop);
  const fadeBottom =
    isVertical && (dynamic ? scrollState.canScrollBottom : requestedBottom);

  const fadeLeft = isHorizontal && (dynamic ? scrollState.canScrollLeft : requestedLeft);
  const fadeRight =
    isHorizontal && (dynamic ? scrollState.canScrollRight : requestedRight);

  // Build mask gradient strings
  let verticalMask: string | null = null;
  if (isVertical) {
    if (fadeTop && fadeBottom) {
      verticalMask = `linear-gradient(to bottom, #0000 0%, #000 ${size}, #000 calc(100% - ${size}), #0000 100%)`;
    } else if (fadeTop) {
      verticalMask = `linear-gradient(to bottom, #0000 0%, #000 ${size}, #000 100%)`;
    } else if (fadeBottom) {
      verticalMask = `linear-gradient(to bottom, #000 0%, #000 calc(100% - ${size}), #0000 100%)`;
    }
  }

  let horizontalMask: string | null = null;
  if (isHorizontal) {
    if (fadeLeft && fadeRight) {
      horizontalMask = `linear-gradient(to right, #0000 0%, #000 ${size}, #000 calc(100% - ${size}), #0000 100%)`;
    } else if (fadeLeft) {
      horizontalMask = `linear-gradient(to right, #0000 0%, #000 ${size}, #000 100%)`;
    } else if (fadeRight) {
      horizontalMask = `linear-gradient(to right, #000 0%, #000 calc(100% - ${size}), #0000 100%)`;
    }
  }

  let combinedMask: string | undefined;
  if (verticalMask && horizontalMask) {
    combinedMask = `${verticalMask}, ${horizontalMask}`;
  } else if (verticalMask) {
    combinedMask = verticalMask;
  } else if (horizontalMask) {
    combinedMask = horizontalMask;
  }

  const overflowClasses = [
    direction === "vertical" ? "overflow-y-auto overflow-x-hidden" : "",
    direction === "horizontal" ? "overflow-x-auto overflow-y-hidden" : "",
    direction === "both" ? "overflow-auto" : "",
  ]
    .filter(Boolean)
    .join(" ");

  const maskStyles: React.CSSProperties = combinedMask
    ? {
        WebkitMaskImage: combinedMask,
        maskImage: combinedMask,
        WebkitMaskComposite: verticalMask && horizontalMask ? "source-in" : undefined,
        maskComposite: verticalMask && horizontalMask ? "intersect" : undefined,
      }
    : {};

  return (
    <div
      ref={container}
      onScroll={handleScroll}
      className={`scroll-mask-container relative ${overflowClasses} ${
        hideScrollbar ? "scroll-mask-hide-scrollbar" : ""
      } ${className}`}
      style={{
        maxHeight,
        height,
        maxWidth,
        width,
        overscrollBehavior: overscroll,
        ...maskStyles,
        ...style,
      }}
    >
      <div className={contentClassName}>{children}</div>
    </div>
  );
}

export default ScrollMask;
