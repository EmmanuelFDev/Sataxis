import { useCallback, useEffect, useState, type RefObject } from 'react';

interface HorizontalViewportState {
  canNavigateLeft: boolean;
  canNavigateRight: boolean;
}

const EMPTY_STATE: HorizontalViewportState = {
  canNavigateLeft: false,
  canNavigateRight: false,
};

function sameState(left: HorizontalViewportState, right: HorizontalViewportState) {
  return left.canNavigateLeft === right.canNavigateLeft
    && left.canNavigateRight === right.canNavigateRight;
}

export function useHorizontalViewportNavigation(
  scrollElementRef: RefObject<HTMLDivElement | null>,
  enabled: boolean,
  layoutSignature: string,
) {
  const [state, setState] = useState<HorizontalViewportState>(EMPTY_STATE);

  const updateState = useCallback(() => {
    const element = scrollElementRef.current;
    if (!enabled || !element) {
      setState(previous => sameState(previous, EMPTY_STATE) ? previous : EMPTY_STATE);
      return;
    }

    const threshold = 4;
    const next = {
      canNavigateLeft: element.scrollLeft > threshold,
      canNavigateRight: element.scrollWidth > element.clientWidth
        && element.scrollLeft + element.clientWidth < element.scrollWidth - threshold,
    };
    setState(previous => sameState(previous, next) ? previous : next);
  }, [enabled, scrollElementRef]);

  useEffect(() => {
    const element = scrollElementRef.current;
    if (!enabled || !element) return;

    const frame = requestAnimationFrame(updateState);
    element.addEventListener('scroll', updateState, { passive: true });
    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(updateState);
    observer?.observe(element);
    if (element.firstElementChild) observer?.observe(element.firstElementChild);

    return () => {
      cancelAnimationFrame(frame);
      element.removeEventListener('scroll', updateState);
      observer?.disconnect();
    };
  }, [enabled, layoutSignature, scrollElementRef, updateState]);

  const navigate = useCallback((direction: 'left' | 'right') => {
    const element = scrollElementRef.current;
    if (!enabled || !element) return;

    const distance = Math.max(240, Math.round(element.clientWidth * 0.72));
    const desired = direction === 'right'
      ? element.scrollLeft + distance
      : element.scrollLeft - distance;
    const maximum = Math.max(0, element.scrollWidth - element.clientWidth);
    const positions = Array.from(
      element.querySelectorAll<HTMLElement>('.MuiDataGrid-columnHeader[data-field]'),
      header => header.offsetLeft,
    );
    const snapped = direction === 'right'
      ? positions.find(position => position >= desired)
      : positions.filter(position => position <= desired).at(-1);

    element.scrollTo({
      left: Math.min(maximum, Math.max(0, snapped ?? desired)),
      behavior: 'smooth',
    });
  }, [enabled, scrollElementRef]);

  return { ...state, navigate };
}
