import { useCallback, useEffect, useRef, useState } from 'react';
import type { MouseEvent as ReactMouseEvent, RefObject } from 'react';

type AutoScrollOrigin = Readonly<{ x: number; y: number }>;

const DEAD_ZONE_PX = 12;
const MAX_SPEED_PX_PER_FRAME = 32;

function velocityForDistance(distance: number): number {
  const effectiveDistance = Math.abs(distance) - DEAD_ZONE_PX;
  if (effectiveDistance <= 0) return 0;
  return Math.sign(distance) * Math.min(
    MAX_SPEED_PX_PER_FRAME,
    Math.max(1, effectiveDistance / 8),
  );
}

export function useMiddleButtonAutoScroll(
  scrollElementRef: RefObject<HTMLDivElement | null>,
  enabled: boolean,
) {
  const [origin, setOrigin] = useState<AutoScrollOrigin | null>(null);
  const originRef = useRef<AutoScrollOrigin | null>(null);
  const pointerRef = useRef<AutoScrollOrigin | null>(null);
  const animationFrameRef = useRef<number | null>(null);

  const stop = useCallback(() => {
    originRef.current = null;
    pointerRef.current = null;
    setOrigin(null);
    if (animationFrameRef.current !== null) {
      window.cancelAnimationFrame(animationFrameRef.current);
      animationFrameRef.current = null;
    }
  }, []);

  useEffect(() => {
    if (!enabled || origin === null) return;

    const handleMouseMove = (event: MouseEvent) => {
      pointerRef.current = { x: event.clientX, y: event.clientY };
    };
    const handleMouseUp = (event: MouseEvent) => {
      if (event.button === 1) stop();
    };
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') stop();
    };
    const handleBlur = () => stop();

    const animate = () => {
      const element = scrollElementRef.current;
      const currentOrigin = originRef.current;
      const pointer = pointerRef.current;
      if (!element || !currentOrigin || !pointer) return;

      element.scrollLeft += velocityForDistance(pointer.x - currentOrigin.x);
      animationFrameRef.current = window.requestAnimationFrame(animate);
    };

    window.addEventListener('mousemove', handleMouseMove);
    window.addEventListener('mouseup', handleMouseUp);
    window.addEventListener('keydown', handleKeyDown);
    window.addEventListener('blur', handleBlur);
    document.documentElement.classList.add('data-table-middle-auto-scroll-active');
    animationFrameRef.current = window.requestAnimationFrame(animate);

    return () => {
      window.removeEventListener('mousemove', handleMouseMove);
      window.removeEventListener('mouseup', handleMouseUp);
      window.removeEventListener('keydown', handleKeyDown);
      window.removeEventListener('blur', handleBlur);
      document.documentElement.classList.remove('data-table-middle-auto-scroll-active');
      if (animationFrameRef.current !== null) {
        window.cancelAnimationFrame(animationFrameRef.current);
        animationFrameRef.current = null;
      }
    };
  }, [enabled, origin, scrollElementRef, stop]);

  useEffect(() => {
    if (!enabled) stop();
    return stop;
  }, [enabled, stop]);

  const handleMouseDown = useCallback((event: ReactMouseEvent<HTMLDivElement>) => {
    if (!enabled || event.button !== 1) return;
    event.preventDefault();
    event.stopPropagation();

    const nextOrigin = { x: event.clientX, y: event.clientY };
    originRef.current = nextOrigin;
    pointerRef.current = nextOrigin;
    setOrigin(nextOrigin);
  }, [enabled, stop]);

  const handleAuxClick = useCallback((event: ReactMouseEvent<HTMLDivElement>) => {
    if (enabled && event.button === 1) event.preventDefault();
  }, [enabled]);

  return {
    active: origin !== null,
    handleMouseDown,
    handleAuxClick,
  };
}
