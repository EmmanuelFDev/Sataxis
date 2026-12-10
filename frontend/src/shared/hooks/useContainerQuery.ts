import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';

const useIsomorphicLayoutEffect = typeof window !== 'undefined' ? useLayoutEffect : useEffect;

export type BreakpointName = 'sm' | 'md' | 'lg' | 'xl';

export const DEFAULT_CONTAINER_BREAKPOINTS: Record<BreakpointName, number> = {
  sm: 480,
  md: 680,
  lg: 960,
  xl: 1200,
};

export interface UseContainerQueryOptions {
  /** Breakpoints personalizados en píxeles */
  breakpoints?: Partial<Record<BreakpointName, number>>;
}

export interface ContainerDimensions {
  width: number;
  height: number;
  isSm: boolean;
  isMd: boolean;
  isLg: boolean;
  isXl: boolean;
  isMeasured: boolean;
}

/**
 * Hook para evaluar breakpoints reactivos basados en el tamaño del contenedor (no de la ventana/pantalla).
 * Similar a useMediaQuery, pero monitorea el ancho de un elemento mediante ResizeObserver.
 *
 * @param thresholdOrOptions Píxeles mínimos numéricos o configuración de breakpoints.
 * @returns Tupla con [ref, matches, dimensions].
 */
export function useContainerQuery<T extends HTMLElement = HTMLDivElement>(
  thresholdOrOptions: number | UseContainerQueryOptions = 680
) {
  const ref = useRef<T | null>(null);
  const [dimensions, setDimensions] = useState<ContainerDimensions>({
    width: 0,
    height: 0,
    isSm: false,
    isMd: false,
    isLg: false,
    isXl: false,
    isMeasured: false,
  });

  const [matches, setMatches] = useState<boolean>(false);

  // Extraer valores primitivos para evitar que referencias de objetos nuevos provoquen re-ejecución del efecto
  const isNumberThreshold = typeof thresholdOrOptions === 'number';
  const customMin = isNumberThreshold ? thresholdOrOptions : undefined;
  const customSm = !isNumberThreshold ? thresholdOrOptions?.breakpoints?.sm : undefined;
  const customMd = !isNumberThreshold ? thresholdOrOptions?.breakpoints?.md : undefined;
  const customLg = !isNumberThreshold ? thresholdOrOptions?.breakpoints?.lg : undefined;
  const customXl = !isNumberThreshold ? thresholdOrOptions?.breakpoints?.xl : undefined;

  const bp = useMemo(() => ({
    sm: customSm ?? DEFAULT_CONTAINER_BREAKPOINTS.sm,
    md: customMd ?? DEFAULT_CONTAINER_BREAKPOINTS.md,
    lg: customLg ?? DEFAULT_CONTAINER_BREAKPOINTS.lg,
    xl: customXl ?? DEFAULT_CONTAINER_BREAKPOINTS.xl,
  }), [customSm, customMd, customLg, customXl]);

  const bpRef = useRef(bp);
  bpRef.current = bp;
  const customMinRef = useRef(customMin);
  customMinRef.current = customMin;

  useIsomorphicLayoutEffect(() => {
    const element = ref.current;
    if (!element || typeof ResizeObserver === 'undefined') return;

    const measure = (w: number, h: number) => {
      const currentBp = bpRef.current;
      const currentMin = customMinRef.current;

      const isSm = w >= currentBp.sm;
      const isMd = w >= currentBp.md;
      const isLg = w >= currentBp.lg;
      const isXl = w >= currentBp.xl;

      setDimensions((prev) => {
        if (
          prev.width === w &&
          prev.height === h &&
          prev.isSm === isSm &&
          prev.isMd === isMd &&
          prev.isLg === isLg &&
          prev.isXl === isXl &&
          prev.isMeasured === true
        ) {
          return prev;
        }
        return {
          width: w,
          height: h,
          isSm,
          isMd,
          isLg,
          isXl,
          isMeasured: true,
        };
      });

      const nextMatches = currentMin !== undefined ? w >= currentMin : isMd;
      setMatches((prev) => (prev === nextMatches ? prev : nextMatches));
    };

    const rect = element.getBoundingClientRect();
    if (rect.width > 0) {
      measure(rect.width, rect.height);
    }

    const observer = new ResizeObserver((entries) => {
      for (const entry of entries) {
        const w = entry.borderBoxSize?.[0]?.inlineSize ?? entry.contentRect.width;
        const h = entry.borderBoxSize?.[0]?.blockSize ?? entry.contentRect.height;
        measure(w, h);
      }
    });

    observer.observe(element);
    return () => observer.disconnect();
  }, [customMin, bp.sm, bp.md, bp.lg, bp.xl]);

  return [ref, matches, dimensions] as const;
}
