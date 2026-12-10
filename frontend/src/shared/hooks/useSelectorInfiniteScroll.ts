import { useRef, type KeyboardEvent, type RefObject, type TouchEvent, type UIEvent, type WheelEvent } from 'react';

interface SelectorInfiniteScrollOptions {
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  isLoading?: boolean;
  fetchNextPage?: () => void | Promise<unknown>;
  threshold?: number;
  scrollRef?: RefObject<HTMLDivElement | null>;
}

/** Sólo carga por interacción; permite continuar si la página quedó sin desbordamiento. */
export function useSelectorInfiniteScroll({
  hasNextPage, isFetchingNextPage, isLoading, fetchNextPage, threshold = 60, scrollRef,
}: SelectorInfiniteScrollOptions) {
  const touchY = useRef<number | null>(null);
  const requestAtEnd = (element: HTMLDivElement) => {
    if (!hasNextPage || isFetchingNextPage || isLoading || !fetchNextPage) return;
    if (element.scrollHeight - element.scrollTop - element.clientHeight <= threshold) void fetchNextPage();
  };
  const underflows = (element: HTMLDivElement) => element.scrollHeight <= element.clientHeight;
  return {
    onScroll: (event: UIEvent<HTMLDivElement>) => requestAtEnd(event.currentTarget),
    onWheel: (event: WheelEvent<HTMLDivElement>) => {
      if (event.deltaY > 0 && underflows(event.currentTarget)) requestAtEnd(event.currentTarget);
    },
    onTouchStart: (event: TouchEvent<HTMLDivElement>) => { touchY.current = event.touches[0]?.clientY ?? null; },
    onTouchMove: (event: TouchEvent<HTMLDivElement>) => {
      const nextY = event.touches[0]?.clientY;
      if (nextY !== undefined && touchY.current !== null && nextY < touchY.current && underflows(event.currentTarget)) requestAtEnd(event.currentTarget);
      touchY.current = nextY ?? null;
    },
    onKeyDown: (event: KeyboardEvent<HTMLDivElement>) => {
      const element = scrollRef?.current ?? event.currentTarget;
      if (['ArrowDown', 'PageDown', 'End'].includes(event.key) && underflows(element)) requestAtEnd(element);
    },
  };
}
