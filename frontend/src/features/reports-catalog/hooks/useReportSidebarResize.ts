import { useEffect, useMemo, useRef, useState } from 'react';
import type { CSSProperties, PointerEvent as ReactPointerEvent } from 'react';

export type ReportSidebarResize = {
  width: number;
  style: CSSProperties;
  beginResize: (event: ReactPointerEvent<HTMLDivElement>) => void;
  resetWidth: () => void;
};

function clamp(value: number, min: number, max: number) {
  return Math.min(max, Math.max(min, value));
}

function readStoredWidth(storageKey: string, fallback: number, min: number, max: number) {
  if (typeof window === 'undefined') return fallback;
  const raw = window.localStorage.getItem(storageKey);
  const parsed = raw ? Number(raw) : Number.NaN;
  return Number.isFinite(parsed) ? clamp(parsed, min, max) : fallback;
}

export function useReportSidebarResize(storageKey: string, defaultWidth = 320, minWidth = 250, maxWidth = 520): ReportSidebarResize {
  const [width, setWidth] = useState(() => readStoredWidth(storageKey, defaultWidth, minWidth, maxWidth));
  const [dragging, setDragging] = useState(false);
  const startRef = useRef({ x: 0, width: defaultWidth });

  useEffect(() => {
    if (typeof window !== 'undefined') window.localStorage.setItem(storageKey, String(width));
  }, [storageKey, width]);

  useEffect(() => {
    if (!dragging) return;
    const previousCursor = document.body.style.cursor;
    const previousSelect = document.body.style.userSelect;
    document.body.style.cursor = 'col-resize';
    document.body.style.userSelect = 'none';

    const onPointerMove = (event: PointerEvent) => {
      const nextWidth = clamp(startRef.current.width + (event.clientX - startRef.current.x), minWidth, maxWidth);
      setWidth(nextWidth);
    };
    const onPointerUp = () => setDragging(false);

    window.addEventListener('pointermove', onPointerMove);
    window.addEventListener('pointerup', onPointerUp, { once: true });
    window.addEventListener('pointercancel', onPointerUp, { once: true });

    return () => {
      document.body.style.cursor = previousCursor;
      document.body.style.userSelect = previousSelect;
      window.removeEventListener('pointermove', onPointerMove);
      window.removeEventListener('pointerup', onPointerUp);
      window.removeEventListener('pointercancel', onPointerUp);
    };
  }, [dragging, maxWidth, minWidth]);

  const style = useMemo(() => ({ '--report-sidebar-width': `${width}px` }) as CSSProperties, [width]);

  function beginResize(event: ReactPointerEvent<HTMLDivElement>) {
    if (event.button !== 0) return;
    startRef.current = { x: event.clientX, width };
    setDragging(true);
    event.preventDefault();
  }

  function resetWidth() {
    setWidth(defaultWidth);
  }

  return { width, style, beginResize, resetWidth };
}
