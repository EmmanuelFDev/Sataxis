import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { useMemo } from 'react';
import { DEFAULT_FLEX_COLUMN_MIN_WIDTH } from '../DataTable.constants';
import type { DataTableColDef } from '../DataTable.types';

export function getSafeCssVarName(field: string): string {
  return field.replace(/[^a-zA-Z0-9_-]/g, '_');
}

export function getGridTemplateColumns(
  columns: readonly (GridColDef | DataTableColDef)[],
  disableHorizontalScroll = false
): string {
  return columns
    .map((col) => {
      let base: string;
      if (col.width !== undefined && col.width !== null) {
        base = typeof col.width === 'number' ? `${col.width}px` : String(col.width);
      } else {
        const flex = col.flex !== undefined ? col.flex : 1;
        if (flex === 0) {
          base = col.minWidth !== undefined ? `${col.minWidth}px` : '100px';
        } else {
          // El encabezado y cada fila son grillas independientes. Un mínimo
          // intrínseco como `max-content` se resuelve con el contenido de cada
          // fila y desalinea visualmente las columnas en viewports angostos.
          // El mínimo numérico conserva la legibilidad y provoca un único scroll
          // horizontal cuando la tabla completa ya no entra en el contenedor.
          const configuredMinimum = col.minWidth
            ?? (disableHorizontalScroll ? 0 : DEFAULT_FLEX_COLUMN_MIN_WIDTH);
          const minimumWidth = disableHorizontalScroll
            ? configuredMinimum
            : Math.max(configuredMinimum, DEFAULT_FLEX_COLUMN_MIN_WIDTH);
          base = `minmax(${minimumWidth}px, ${flex}fr)`;
        }
      }

      const isNonResizable =
        col.field === '__selection__' ||
        col.field === 'actions' ||
        (col as any).disableColumnResize === true ||
        (col as any).resizable === false;

      if (isNonResizable) {
        return base;
      }

      const safeField = getSafeCssVarName(col.field);
      return `var(--col-width-${safeField}, ${base})`;
    })
    .join(' ');
}

export function getMinimumTableWidth(
  columns: readonly (GridColDef | DataTableColDef)[],
  disableHorizontalScroll = false
): number {
  if (disableHorizontalScroll) return 0;

  return columns.reduce((total, col) => {
    if (typeof col.width === 'number') return total + col.width;

    const flex = col.flex !== undefined ? col.flex : 1;
    if (flex === 0) return total + (col.minWidth ?? 100);

    return total + Math.max(col.minWidth ?? DEFAULT_FLEX_COLUMN_MIN_WIDTH, DEFAULT_FLEX_COLUMN_MIN_WIDTH);
  }, 0);
}

export interface UseColumnModelParams<T extends GridValidRowModel = GridValidRowModel> {
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  containerWidth: number;
  disableHorizontalScroll?: boolean;
  columnWidths?: Record<string, number>;
  hasHierarchy?: boolean;
}

export interface ColumnModel<T extends GridValidRowModel = GridValidRowModel> {
  /** Columnas después de filtrar por responsividad y aplicar anchos manuales */
  effectiveColumns: (GridColDef<T> | DataTableColDef<T>)[];
  /** Definición CSS grid-template-columns */
  gridTemplateColumns: string;
  /** Ancho mínimo estable derivado de las columnas, independiente de las filas visibles */
  minimumTableWidth: number;
  /** Indica si alguna columna tiene configuración responsive de minContainerWidth */
  hasResponsiveColumns: boolean;
  /** Índice de la columna reservada para el árbol jerárquico (-1 si no aplica) */
  treeColIndex: number;
  /** Índice de la primera columna de contenido (excluyendo selección) */
  firstContentColIndex: number;
  /** Clave serializada de campos visibles para detectar cambios de breakpoint */
  visibleFieldsKey: string;
  /** Función para comprobar si una columna específica está actualmente visible */
  isFieldVisible: (field: string) => boolean;
}

export function useColumnModel<T extends GridValidRowModel = GridValidRowModel>({
  columns,
  containerWidth,
  disableHorizontalScroll = false,
  columnWidths = {},
  hasHierarchy = false,
}: UseColumnModelParams<T>): ColumnModel<T> {
  // Comprobar si existen columnas con reglas responsive
  const hasResponsiveColumns = useMemo(() => {
    return columns.some((col) => {
      const resp = (col as DataTableColDef<T>).responsive;
      return typeof resp?.minContainerWidth === 'number' && resp.minContainerWidth > 0;
    });
  }, [columns]);

  // Filtrar columnas visibles según el ancho del contenedor
  const effectiveColumnsWithoutWidths = useMemo(() => {
    if (!hasResponsiveColumns || containerWidth <= 0) {
      return columns;
    }

    return columns.filter((col) => {
      const resp = (col as DataTableColDef<T>).responsive;
      if (typeof resp?.minContainerWidth !== 'number') return true;
      return containerWidth >= resp.minContainerWidth;
    });
  }, [columns, hasResponsiveColumns, containerWidth]);

  // Aplicar anchos personalizados por resize
  const effectiveColumns = useMemo(() => {
    const hasCustomWidths = Object.keys(columnWidths).length > 0;
    if (!hasCustomWidths) {
      return effectiveColumnsWithoutWidths;
    }

    return effectiveColumnsWithoutWidths.map((col) => {
      const customWidth = columnWidths[col.field];
      if (customWidth !== undefined) {
        return {
          ...col,
          width: customWidth,
          flex: undefined,
        };
      }
      return col;
    });
  }, [effectiveColumnsWithoutWidths, columnWidths]);

  const gridTemplateColumns = useMemo(() => {
    return getGridTemplateColumns(effectiveColumns, disableHorizontalScroll);
  }, [effectiveColumns, disableHorizontalScroll]);

  const minimumTableWidth = useMemo(() => {
    return getMinimumTableWidth(effectiveColumns, disableHorizontalScroll);
  }, [effectiveColumns, disableHorizontalScroll]);

  const treeColIndex = useMemo(() => {
    if (!hasHierarchy) return -1;
    return effectiveColumns.findIndex((c) => c.field !== '__selection__');
  }, [hasHierarchy, effectiveColumns]);

  const firstContentColIndex = useMemo(() => {
    const idx = effectiveColumns.findIndex((c) => c.field !== '__selection__');
    return idx >= 0 ? idx : 0;
  }, [effectiveColumns]);

  const visibleFieldsKey = useMemo(() => {
    return effectiveColumns.map((c) => c.field).join(',');
  }, [effectiveColumns]);

  const isFieldVisible = useMemo(() => {
    const set = new Set(effectiveColumns.map((c) => c.field));
    return (field: string) => set.has(field);
  }, [effectiveColumns]);

  return {
    effectiveColumns,
    gridTemplateColumns,
    minimumTableWidth,
    hasResponsiveColumns,
    treeColIndex,
    firstContentColIndex,
    visibleFieldsKey,
    isFieldVisible,
  };
}
