import { useCallback, useEffect, useState } from 'react';

export interface VirtualItem {
  index: number;
  start: number;
  end: number;
  size: number;
}

export interface UseHierarchyVirtualizerOptions {
  count: number;
  rowHeight: number;
  overscan?: number;
  scrollElementRef: React.RefObject<HTMLElement | null>;
}

/**
 * Virtualizador liviano sin dependencias externas para listas de filas de altura fija.
 * Calcula el rango visible en función del scroll del contenedor y aplica un overscan
 * configurable para evitar flashes al hacer scroll rápido.
 */
export function useHierarchyVirtualizer({
  count,
  rowHeight,
  overscan = 8,
  scrollElementRef,
}: UseHierarchyVirtualizerOptions) {
  const [scrollTop, setScrollTop] = useState(0);
  const [containerHeight, setContainerHeight] = useState(600);

  const totalHeight = count * rowHeight;

  useEffect(() => {
    const el = scrollElementRef.current;
    if (!el) return;

    const onScroll = () => setScrollTop(el.scrollTop);
    const ro = new ResizeObserver((entries) => {
      const entry = entries[0];
      if (entry) {
        setContainerHeight(entry.contentRect.height);
      }
    });

    el.addEventListener('scroll', onScroll, { passive: true });
    ro.observe(el);

    setScrollTop(el.scrollTop);
    setContainerHeight(el.clientHeight);

    return () => {
      el.removeEventListener('scroll', onScroll);
      ro.disconnect();
    };
  }, [scrollElementRef]);

  const startIndex = Math.max(0, Math.floor(scrollTop / rowHeight) - overscan);
  const endIndex = Math.min(
    count - 1,
    Math.ceil((scrollTop + containerHeight) / rowHeight) + overscan,
  );

  const virtualItems: VirtualItem[] = [];
  for (let i = startIndex; i <= endIndex; i++) {
    virtualItems.push({
      index: i,
      start: i * rowHeight,
      end: (i + 1) * rowHeight,
      size: rowHeight,
    });
  }

  const scrollToIndex = useCallback(
    (index: number, behavior: ScrollBehavior = 'smooth') => {
      const el = scrollElementRef.current;
      if (!el) return;
      const top = index * rowHeight;
      el.scrollTo({ top, behavior });
    },
    [scrollElementRef, rowHeight],
  );

  return {
    virtualItems,
    totalHeight,
    startIndex,
    endIndex,
    scrollToIndex,
  };
}
