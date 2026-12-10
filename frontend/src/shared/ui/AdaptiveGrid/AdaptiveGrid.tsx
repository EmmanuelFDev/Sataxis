import { cn } from '@/lib/utils';
import { useMemo, type ReactNode } from 'react';
import {
  useContainerQuery,
  type BreakpointName,
  type UseContainerQueryOptions,
} from '@/shared/hooks/useContainerQuery';

export interface AdaptiveGridColumnsConfig {
  base?: number;
  sm?: number;
  md?: number;
  lg?: number;
  xl?: number;
}

export interface AdaptiveGridProps {
  /**
   * Configuración de columnas:
   * - Objeto por breakpoint: `{ base: 1, md: 2, lg: 3 }`
   * - Número fijo: `2`
   */
  cols?: number | AdaptiveGridColumnsConfig;
  /**
   * Ancho mínimo sugerido por columna (en px) para cálculo automático.
   * Si se especifica, calcula dinámicamente cuántas columnas caben en el ancho del contenedor.
   */
  minItemWidth?: number;
  /** Breakpoints personalizados en píxeles */
  breakpoints?: UseContainerQueryOptions['breakpoints'];
  /** Clases de separación entre filas y columnas, por defecto 'gap-4' */
  gap?: string;
  className?: string;
  style?: React.CSSProperties;
  children: ReactNode;
}

/**
 * Componente de grilla dinámico y agnóstico que adapta sus columnas al ancho de su contenedor padre
 * (y no al ancho de la pantalla completa del navegador).
 * Ideal para formularios en drawers resizables, diálogos modales o paneles divididos.
 */
export function AdaptiveGrid({
  cols = { base: 1, md: 2 },
  minItemWidth,
  breakpoints,
  gap = 'gap-4',
  className,
  style,
  children,
}: AdaptiveGridProps) {
  const memoizedBreakpoints = useMemo(
    () => breakpoints,
    [breakpoints?.sm, breakpoints?.md, breakpoints?.lg, breakpoints?.xl]
  );
  const [ref, , dimensions] = useContainerQuery<HTMLDivElement>({ breakpoints: memoizedBreakpoints });

  const isReady = typeof cols === 'number' || dimensions.isMeasured;

  const activeCols = useMemo(() => {
    // Si se especifica minItemWidth y ya se midió el ancho, calcular automáticamente
    if (minItemWidth && dimensions.width > 0) {
      const calculated = Math.floor(dimensions.width / minItemWidth);
      const maxCols = typeof cols === 'number' ? cols : 6;
      return Math.max(1, Math.min(calculated, maxCols));
    }

    if (typeof cols === 'number') {
      return cols;
    }

    // Evaluación en orden decreciente de breakpoint del contenedor
    if (dimensions.isXl && cols.xl !== undefined) return cols.xl;
    if (dimensions.isLg && cols.lg !== undefined) return cols.lg;
    if (dimensions.isMd && cols.md !== undefined) return cols.md;
    if (dimensions.isSm && cols.sm !== undefined) return cols.sm;
    return cols.base ?? 1;
  }, [cols, minItemWidth, dimensions]);

  return (
    <div
      ref={ref}
      className={cn('grid w-full', gap, !isReady && 'opacity-0 pointer-events-none', className)}
      style={{
        ...style,
        gridTemplateColumns: `repeat(${activeCols}, minmax(0, 1fr))`,
        containerType: 'inline-size',
      }}
    >
      {children}
    </div>
  );
}

export type { BreakpointName };
