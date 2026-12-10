import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type PointerEvent,
  type RefObject,
} from 'react';

interface HorizontalViewportScrollbarProps {
  scrollElementRef: RefObject<HTMLDivElement | null>;
  leftInset: number;
  rightInset: number;
  forceVisible?: boolean;
}

const MIN_THUMB_WIDTH = 36;

export function HorizontalViewportScrollbar({
  scrollElementRef,
  leftInset,
  rightInset,
  forceVisible = false,
}: HorizontalViewportScrollbarProps) {
  const trackRef = useRef<HTMLDivElement | null>(null);
  const dragRef = useRef<{ pointerX: number; scrollLeft: number } | null>(null);
  const [metrics, setMetrics] = useState({ scrollLeft: 0, scrollWidth: 0, clientWidth: 0 });
  const { scrollLeft, scrollWidth, clientWidth } = metrics;
  const maximumScroll = Math.max(0, scrollWidth - clientWidth);

  const updateMetrics = useCallback(() => {
    const element = scrollElementRef.current;
    if (!element) return;
    const next = {
      scrollLeft: Math.round(element.scrollLeft),
      scrollWidth: element.scrollWidth,
      clientWidth: element.clientWidth,
    };
    setMetrics(current => current.scrollLeft === next.scrollLeft
      && current.scrollWidth === next.scrollWidth
      && current.clientWidth === next.clientWidth
      ? current
      : next);
  }, [scrollElementRef]);

  useEffect(() => {
    const element = scrollElementRef.current;
    if (!element) return;
    const frame = requestAnimationFrame(updateMetrics);
    element.addEventListener('scroll', updateMetrics, { passive: true });
    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(updateMetrics);
    observer?.observe(element);
    if (element.firstElementChild) observer?.observe(element.firstElementChild);
    return () => {
      cancelAnimationFrame(frame);
      element.removeEventListener('scroll', updateMetrics);
      observer?.disconnect();
    };
  }, [scrollElementRef, updateMetrics]);

  const onScrollTo = (left: number) => {
    const element = scrollElementRef.current;
    if (!element) return;
    element.scrollLeft = Math.min(maximumScroll, Math.max(0, left));
  };

  if (maximumScroll <= 4) return null;

  const trackWidth = trackRef.current?.clientWidth ?? clientWidth;
  const proportionalWidth = trackWidth * (clientWidth / scrollWidth);
  const thumbWidth = Math.max(MIN_THUMB_WIDTH, Math.min(trackWidth, proportionalWidth));
  const thumbTravel = Math.max(0, trackWidth - thumbWidth);
  const thumbLeft = maximumScroll > 0 ? (scrollLeft / maximumScroll) * thumbTravel : 0;

  const scrollFromThumbPosition = (position: number) => {
    if (thumbTravel <= 0) return;
    onScrollTo((Math.min(thumbTravel, Math.max(0, position)) / thumbTravel) * maximumScroll);
  };

  const handleTrackPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    if (event.target !== event.currentTarget) return;
    const bounds = event.currentTarget.getBoundingClientRect();
    scrollFromThumbPosition(event.clientX - bounds.left - thumbWidth / 2);
  };

  const handleThumbPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.currentTarget.setPointerCapture(event.pointerId);
    dragRef.current = { pointerX: event.clientX, scrollLeft };
  };

  const handleThumbPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    const drag = dragRef.current;
    if (!drag || thumbTravel <= 0) return;
    const scrollDelta = ((event.clientX - drag.pointerX) / thumbTravel) * maximumScroll;
    onScrollTo(drag.scrollLeft + scrollDelta);
  };

  const handleThumbPointerEnd = (event: PointerEvent<HTMLDivElement>) => {
    dragRef.current = null;
    if (event.currentTarget.hasPointerCapture(event.pointerId)) {
      event.currentTarget.releasePointerCapture(event.pointerId);
    }
  };

  const handleKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const page = Math.max(160, clientWidth * 0.72);
    const steps: Partial<Record<string, number>> = {
      ArrowLeft: scrollLeft - 48,
      ArrowRight: scrollLeft + 48,
      PageUp: scrollLeft - page,
      PageDown: scrollLeft + page,
      Home: 0,
      End: maximumScroll,
    };
    const next = steps[event.key];
    if (next === undefined) return;
    event.preventDefault();
    onScrollTo(next);
  };

  return (
    <div
      className="data-table-horizontal-scrollbar group/horizontal-scrollbar absolute bottom-0 z-[95] flex h-8 items-end px-2 pb-1"
      style={{ left: leftInset, right: rightInset + 10 }}
    >
      <div
        ref={trackRef}
        role="scrollbar"
        data-horizontal-navigation-tour-scrollbar
        aria-label="Desplazamiento horizontal de columnas"
        aria-orientation="horizontal"
        aria-valuemin={0}
        aria-valuemax={maximumScroll}
        aria-valuenow={Math.round(scrollLeft)}
        tabIndex={0}
        className={`relative h-1.5 w-full cursor-pointer rounded-full bg-transparent transition-opacity duration-150 focus-visible:outline-none ${
          forceVisible
            ? 'opacity-100'
            : 'opacity-0 group-hover/horizontal-scrollbar:opacity-100 focus-visible:opacity-100'
        }`}
        onPointerDown={handleTrackPointerDown}
        onKeyDown={handleKeyDown}
      >
        <div
          aria-hidden="true"
          className="absolute inset-y-0 cursor-grab rounded-full bg-[color-mix(in_srgb,var(--text-secondary-color)_58%,transparent)] hover:bg-[color-mix(in_srgb,var(--text-primary-color)_66%,transparent)] active:cursor-grabbing"
          style={{ left: thumbLeft, width: thumbWidth }}
          onPointerDown={handleThumbPointerDown}
          onPointerMove={handleThumbPointerMove}
          onPointerUp={handleThumbPointerEnd}
          onPointerCancel={handleThumbPointerEnd}
        />
      </div>
    </div>
  );
}
