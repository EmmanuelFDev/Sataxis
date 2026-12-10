import { useEffect, useRef } from "react";

export interface UseInfiniteScrollSentinelOptions {
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  threshold?: number;
}

/**
 * Hook reutilizable para disparar `fetchNextPage` cuando un elemento sentinel
 * entra en el viewport del contenedor con scroll mediante IntersectionObserver.
 */
export function useInfiniteScrollSentinel({
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  threshold = 0.1,
}: UseInfiniteScrollSentinelOptions) {
  const sentinelRef = useRef<HTMLDivElement>(null);
  const hasNextPageRef = useRef(hasNextPage);
  hasNextPageRef.current = hasNextPage;

  const isFetchingRef = useRef(isFetchingNextPage);
  isFetchingRef.current = isFetchingNextPage;

  const fetchNextPageRef = useRef(fetchNextPage);
  fetchNextPageRef.current = fetchNextPage;

  const isLoadingRef = useRef(isLoading);
  isLoadingRef.current = isLoading;

  useEffect(() => {
    const sentinel = sentinelRef.current;
    if (!sentinel) return;

    const scrollContainer = sentinel.parentElement;
    if (!scrollContainer) return;

    const observer = new IntersectionObserver(
      ([entry]) => {
        if (
          entry.isIntersecting &&
          hasNextPageRef.current &&
          !isFetchingRef.current &&
          !isLoadingRef.current &&
          fetchNextPageRef.current &&
          scrollContainer.scrollHeight > scrollContainer.clientHeight
        ) {
          isFetchingRef.current = true;
          void fetchNextPageRef.current();
        }
      },
      { root: scrollContainer, threshold }
    );

    observer.observe(sentinel);
    return () => observer.disconnect();
  }, [threshold]);

  return sentinelRef;
}
