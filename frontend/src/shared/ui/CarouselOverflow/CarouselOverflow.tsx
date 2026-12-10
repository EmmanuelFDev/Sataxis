import React, {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from "react";
import "./CarouselOverflow.css";
import type { CarouselOverflowProps } from "./CarouselOverflow.types";

function formatSize(val: string | number | undefined): string {
  if (val === undefined) return "3.5rem";
  if (typeof val === "number") return `${val}px`;
  return val;
}

export const CarouselOverflow = React.forwardRef<
  HTMLDivElement,
  CarouselOverflowProps
>(function CarouselOverflow(
  {
    children,
    gap,
    scrollAmount = "auto",
    fadeSize = "3.5rem",
    hideScrollbar = true,
    showArrows = false,
    wrapChildren = false,
    activeSelector = '.selected, [aria-selected="true"], .active',
    onScroll: externalOnScroll,
    onNearEnd,
    className = "",
    style,
  },
  forwardedRef
) {
  const [showControls, setShowControls] = useState(false);
  const [canScrollLeft, setCanScrollLeft] = useState(false);
  const [canScrollRight, setCanScrollRight] = useState(false);
  const [hoveredEdge, setHoveredEdge] = useState<"left" | "right" | null>(null);

  const showControlsRef = useRef(false);
  const canScrollLeftRef = useRef(false);
  const canScrollRightRef = useRef(false);

  const localContainerRef = useRef<HTMLDivElement>(null);
  const scrollRef = useRef<HTMLDivElement>(null);
  const onNearEndRef = useRef(onNearEnd);
  const nearEndFiredRef = useRef(false);

  useEffect(() => {
    onNearEndRef.current = onNearEnd;
  }, [onNearEnd]);

  const checkOverflow = useCallback(() => {
    const containerEl = localContainerRef.current;
    const scrollEl = scrollRef.current;
    if (!containerEl || !scrollEl) return;

    const containerWidth = scrollEl.clientWidth;
    const scrollWidth = scrollEl.scrollWidth;
    const scrollLeft = scrollEl.scrollLeft;
    const maxScrollLeft = Math.max(0, scrollWidth - containerWidth);

    const hasOverflow = scrollWidth > containerWidth + 2;
    if (showControlsRef.current !== hasOverflow) {
      showControlsRef.current = hasOverflow;
      setShowControls(hasOverflow);
    }

    if (hasOverflow) {
      // Los navegadores pueden dejar fracciones subpíxel al llegar a los extremos.
      // Una tolerancia pequeña evita ofrecer navegación cuando ya no queda contenido.
      const edgeTolerance = 1;
      const newCanLeft = scrollLeft > edgeTolerance;
      const newCanRight = maxScrollLeft - scrollLeft > edgeTolerance;
      if (canScrollLeftRef.current !== newCanLeft) {
        canScrollLeftRef.current = newCanLeft;
        setCanScrollLeft(newCanLeft);
      }
      if (canScrollRightRef.current !== newCanRight) {
        canScrollRightRef.current = newCanRight;
        setCanScrollRight(newCanRight);
      }
    } else {
      if (canScrollLeftRef.current) {
        canScrollLeftRef.current = false;
        setCanScrollLeft(false);
      }
      if (canScrollRightRef.current) {
        canScrollRightRef.current = false;
        setCanScrollRight(false);
      }
    }
  }, []);

  useEffect(() => {
    if (hoveredEdge === "left" && !canScrollLeft) {
      setHoveredEdge(null);
    }
    if (hoveredEdge === "right" && !canScrollRight) {
      setHoveredEdge(null);
    }
  }, [canScrollLeft, canScrollRight, hoveredEdge]);

  const getScrollDistance = useCallback((): number => {
    const scrollEl = scrollRef.current;
    if (!scrollEl) return 200;
    if (scrollAmount === "auto") {
      return Math.max(scrollEl.clientWidth * 0.7, 180);
    }
    return typeof scrollAmount === "number" ? scrollAmount : 200;
  }, [scrollAmount]);

  const scrollTo = useCallback(
    (direction: "left" | "right") => {
      const scrollEl = scrollRef.current;
      if (!scrollEl) return;
      const distance = getScrollDistance();
      const current = scrollEl.scrollLeft;
      const newScrollLeft =
        direction === "left"
          ? Math.max(0, current - distance)
          : current + distance;

      const prefersReducedMotion =
        typeof window !== "undefined" &&
        window.matchMedia?.("(prefers-reduced-motion: reduce)").matches;

      scrollEl.scrollTo({
        left: newScrollLeft,
        behavior: prefersReducedMotion ? "auto" : "smooth",
      });
    },
    [getScrollDistance]
  );

  const scrollToActiveItem = useCallback(
    (smooth = true) => {
      const scrollEl = scrollRef.current;
      const containerEl = localContainerRef.current;
      if (!scrollEl || !containerEl) return;

      const activeElement = scrollEl.querySelector(
        activeSelector
      ) as HTMLElement | null;
      if (!activeElement) return;

      const containerWidth = containerEl.clientWidth;
      const scrollWidth = scrollEl.scrollWidth;
      if (containerWidth === 0 || scrollWidth === 0) return;

      const maxScrollLeft = Math.max(0, scrollWidth - containerWidth);
      const currentScrollLeft = scrollEl.scrollLeft;

      const fadeOffset = typeof fadeSize === 'number'
        ? fadeSize
        : typeof fadeSize === 'string' && fadeSize.endsWith('rem')
          ? parseFloat(fadeSize) * 16
          : parseFloat(String(fadeSize)) || 48;

      const safeMargin = showArrows ? 44 : Math.max(20, fadeOffset + 16);

      const activeRect = activeElement.getBoundingClientRect();
      const scrollRect = scrollEl.getBoundingClientRect();
      const elementLeft = activeRect.left - scrollRect.left + currentScrollLeft;
      const elementRight = elementLeft + activeRect.width;

      const visibleLeft =
        currentScrollLeft + (canScrollLeftRef.current ? safeMargin : 0);
      const visibleRight =
        currentScrollLeft +
        containerWidth -
        (canScrollRightRef.current ? safeMargin : 0);

      let newScrollLeft = currentScrollLeft;
      if (elementLeft < visibleLeft) {
        // Hacia la izquierda: desplaza para mostrar el inicio del item con margen seguro
        newScrollLeft = Math.max(0, elementLeft - safeMargin);
      } else if (elementRight > visibleRight) {
        // Hacia la derecha: desplaza para mostrar el final del item con margen seguro
        newScrollLeft = Math.min(
          maxScrollLeft,
          elementRight - containerWidth + safeMargin
        );
      } else {
        return;
      }

      scrollEl.scrollTo({
        left: newScrollLeft,
        behavior: smooth ? "smooth" : "auto",
      });
    },
    [activeSelector, showArrows, fadeSize]
  );

  // Observer for active tab / class / aria changes
  useEffect(() => {
    const el = scrollRef.current;
    if (!el) return;

    let timeout: ReturnType<typeof setTimeout>;
    const observer = new MutationObserver(() => {
      clearTimeout(timeout);
      timeout = setTimeout(() => {
        checkOverflow();
        scrollToActiveItem(true);
      }, 20);
    });

    observer.observe(el, {
      subtree: true,
      attributes: true,
      attributeFilter: ["class", "aria-selected"],
    });

    return () => {
      observer.disconnect();
      clearTimeout(timeout);
    };
  }, [checkOverflow, scrollToActiveItem]);

  useLayoutEffect(() => {
    const id = requestAnimationFrame(() => {
      checkOverflow();
      scrollToActiveItem(false);
    });
    const tId = setTimeout(() => {
      checkOverflow();
      scrollToActiveItem(true);
    }, 50);

    return () => {
      cancelAnimationFrame(id);
      clearTimeout(tId);
    };
  }, [checkOverflow, scrollToActiveItem]);

  useEffect(() => {
    checkOverflow();
    scrollToActiveItem(false);

    const handleResize = () => {
      checkOverflow();
      scrollToActiveItem(false);
    };
    window.addEventListener("resize", handleResize);

    const scrollElement = scrollRef.current;
    let resizeObserver: ResizeObserver | null = null;

    if (localContainerRef.current && typeof ResizeObserver !== 'undefined') {
      resizeObserver = new ResizeObserver(handleResize);
      resizeObserver.observe(localContainerRef.current);
      if (scrollElement) {
        resizeObserver.observe(scrollElement);
      }
    }

    const tId = setTimeout(() => {
      checkOverflow();
      scrollToActiveItem(true);
    }, 120);

    return () => {
      window.removeEventListener("resize", handleResize);
      resizeObserver?.disconnect();
      clearTimeout(tId);
    };
  }, [checkOverflow, scrollToActiveItem]);

  const handleScroll = (e: React.UIEvent<HTMLDivElement>) => {
    checkOverflow();
    externalOnScroll?.(e);

    // Near end trigger
    const el = scrollRef.current;
    if (el && localContainerRef.current && onNearEndRef.current) {
      const { scrollLeft, scrollWidth } = el;
      const maxScrollLeft = scrollWidth - localContainerRef.current.clientWidth;
      if (
        maxScrollLeft > 0 &&
        scrollLeft >= maxScrollLeft * 0.85 &&
        !nearEndFiredRef.current
      ) {
        nearEndFiredRef.current = true;
        onNearEndRef.current();
      }
    }
  };

  // Wheel horizontal scroll
  useEffect(() => {
    const el = scrollRef.current;
    if (!el) return;

    const handleWheel = (e: WheelEvent) => {
      if (showControlsRef.current && Math.abs(e.deltaY) > Math.abs(e.deltaX)) {
        e.preventDefault();
        el.scrollLeft += e.deltaY;
      }
    };

    el.addEventListener("wheel", handleWheel, { passive: false });
    return () => el.removeEventListener("wheel", handleWheel);
  }, []);

  // Compute CSS mask gradient
  const size = formatSize(fadeSize);
  let maskString: string | undefined;

  if (showControls) {
    if (canScrollLeft && canScrollRight) {
      maskString = `linear-gradient(to right, #0000 0%, #000 ${size}, #000 calc(100% - ${size}), #0000 100%)`;
    } else if (canScrollLeft) {
      maskString = `linear-gradient(to right, #0000 0%, #000 ${size}, #000 100%)`;
    } else if (canScrollRight) {
      maskString = `linear-gradient(to right, #000 0%, #000 calc(100% - ${size}), #0000 100%)`;
    }
  }

  const maskStyles: React.CSSProperties = maskString
    ? {
        WebkitMaskImage: maskString,
        maskImage: maskString,
      }
    : {};

  return (
    <div
      ref={forwardedRef || localContainerRef}
      className={`carousel-overflow-container relative flex items-center w-full min-w-0 ${className}`}
      style={style}
      onPointerMove={(event) => {
        if (!showArrows || !showControls) return;
        const rect = event.currentTarget.getBoundingClientRect();
        const pointerX = event.clientX - rect.left;
        const edgeWidth = Math.min(56, rect.width / 3);
        const nextEdge = canScrollLeft && pointerX <= edgeWidth
          ? "left"
          : canScrollRight && pointerX >= rect.width - edgeWidth
            ? "right"
            : null;
        setHoveredEdge(previous => previous === nextEdge ? previous : nextEdge);
      }}
      onPointerLeave={() => setHoveredEdge(null)}
    >
      {/* El control solo existe mientras se apunta a un borde desplazable. */}
      {showArrows && canScrollLeft && hoveredEdge === "left" && (
        <button
          type="button"
          aria-label="Desplazar hacia la izquierda"
          title="Desplazar hacia la izquierda"
          onClick={() => scrollTo("left")}
          className="carousel-overflow-edge-control carousel-overflow-edge-control--visible absolute left-0 top-0 bottom-0 z-30 flex cursor-pointer items-center justify-center outline-none"
          style={{
            boxShadow: "none",
            border: "none",
            borderRadius: 0,
            background: "transparent",
          }}
        >
          <svg
            aria-hidden="true"
            width="18"
            height="18"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.6"
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <path d="M15 18l-6-6 6-6" />
          </svg>
        </button>
      )}

      {/* Scrollable Track with CSS Mask */}
      <div
        ref={scrollRef}
        onScroll={handleScroll}
        className={`carousel-overflow-track w-full min-w-0 ${
          hideScrollbar ? "carousel-overflow-scrollbar-hide" : ""
        } ${showControls ? "overflow-x-auto overflow-y-hidden" : "overflow-hidden"}`}
        style={{
          ...maskStyles,
          gap: gap ? `${gap}px` : undefined,
        }}
      >
        {wrapChildren
          ? React.Children.map(children, (child, index) => (
              <div key={index} className="shrink-0 inline-flex">
                {child}
              </div>
            ))
          : children}
      </div>

      {showArrows && canScrollRight && hoveredEdge === "right" && (
        <button
          type="button"
          aria-label="Desplazar hacia la derecha"
          title="Desplazar hacia la derecha"
          onClick={() => scrollTo("right")}
          className="carousel-overflow-edge-control carousel-overflow-edge-control--visible absolute right-0 top-0 bottom-0 z-30 flex cursor-pointer items-center justify-center outline-none"
          style={{
            boxShadow: "none",
            border: "none",
            borderRadius: 0,
            background: "transparent",
          }}
        >
          <svg
            aria-hidden="true"
            width="18"
            height="18"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.6"
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <path d="M9 6l6 6-6 6" />
          </svg>
        </button>
      )}
    </div>
  );
});

CarouselOverflow.displayName = "CarouselOverflow";

export default CarouselOverflow;
