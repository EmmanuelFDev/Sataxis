import { useCallback, useEffect, useRef, useState } from 'react';

export interface UseSidebarResizeOptions {
  storageKey?: string;
  defaultWidth?: number;
  minWidth?: number;
  maxWidth?: number;
  collapseThreshold?: number;
  isCollapsed?: boolean;
  onCollapse: () => void;
}

export interface UseSidebarResizeReturn {
  width: number;
  isDragging: boolean;
  handlePointerDown: (e: React.PointerEvent<HTMLDivElement>) => void;
  resetWidth: () => void;
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

function readStoredWidth(storageKey: string, fallback: number, min: number, max: number): number {
  if (typeof window === 'undefined') return fallback;
  try {
    const raw = window.localStorage.getItem(storageKey);
    const parsed = raw ? Number(raw) : Number.NaN;
    return Number.isFinite(parsed) ? clamp(parsed, min, max) : fallback;
  } catch {
    return fallback;
  }
}

export function useSidebarResize({
  storageKey = 'sataxis_sidebar_width',
  defaultWidth = 248,
  minWidth = 160,
  maxWidth = 420,
  collapseThreshold = 10,
  isCollapsed = false,
  onCollapse,
}: UseSidebarResizeOptions): UseSidebarResizeReturn {
  const [width, setWidth] = useState(() => readStoredWidth(storageKey, defaultWidth, minWidth, maxWidth));
  const [isDragging, setIsDragging] = useState(false);
  const onCollapseRef = useRef(onCollapse);
  onCollapseRef.current = onCollapse;
  const wasCollapsedRef = useRef(isCollapsed);

  // Cada vez que se vuelve a abrir luego de cerrarse, debe volver al ancho default como mínimo
  useEffect(() => {
    if (wasCollapsedRef.current && !isCollapsed) {
      setWidth((current) => Math.max(defaultWidth, current));
    }
    wasCollapsedRef.current = isCollapsed;
  }, [isCollapsed, defaultWidth]);

  // Persistir en localStorage únicamente anchos válidos (mayores o iguales al mínimo)
  useEffect(() => {
    if (typeof window === 'undefined') return;
    try {
      if (width >= minWidth) {
        window.localStorage.setItem(storageKey, String(width));
      }
    } catch {
      // Ignorar restricciones de almacenamiento local
    }
  }, [storageKey, width, minWidth]);

  const handlePointerDown = useCallback((e: React.PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return; // Solo responder al click primario / botón izquierdo
    e.preventDefault();
    e.stopPropagation();
    setIsDragging(true);
  }, []);

  useEffect(() => {
    if (!isDragging) return;

    const previousCursor = document.body.style.cursor;
    const previousUserSelect = document.body.style.userSelect;
    document.body.style.cursor = 'col-resize';
    document.body.style.userSelect = 'none';

    const onPointerMove = (event: PointerEvent) => {
      const mouseX = event.clientX;

      // Si el cursor se desplaza por debajo del umbral de 10 px, se colapsa automáticamente
      if (mouseX < collapseThreshold) {
        setIsDragging(false);
        onCollapseRef.current();
        return;
      }

      const nextWidth = clamp(mouseX, minWidth, maxWidth);
      setWidth(nextWidth);
    };

    const onPointerUp = () => {
      setIsDragging(false);
      window.dispatchEvent(new Event('resize'));
      setTimeout(() => {
        window.dispatchEvent(new Event('resize'));
      }, 50);
    };

    window.addEventListener('pointermove', onPointerMove);
    window.addEventListener('pointerup', onPointerUp, { once: true });
    window.addEventListener('pointercancel', onPointerUp, { once: true });

    return () => {
      document.body.style.cursor = previousCursor;
      document.body.style.userSelect = previousUserSelect;
      window.removeEventListener('pointermove', onPointerMove);
      window.removeEventListener('pointerup', onPointerUp);
      window.removeEventListener('pointercancel', onPointerUp);
    };
  }, [isDragging, collapseThreshold, minWidth, maxWidth]);

  const resetWidth = useCallback(() => {
    setWidth(defaultWidth);
  }, [defaultWidth]);

  return {
    width,
    isDragging,
    handlePointerDown,
    resetWidth,
  };
}
