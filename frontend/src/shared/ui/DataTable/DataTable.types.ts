import type { GridColDef, GridRenderCellParams, GridValidRowModel } from '@mui/x-data-grid';
import type React from 'react';

export type DataTableLoadingVariant = 'skeleton' | 'spinner';
export type DataTableRowHeight = number | 'auto';
export type DataTableVirtualizationMode = 'auto' | 'off' | 'on';
export type DataTableHorizontalNavigation = 'native' | 'viewport';
export type DataTablePinnedSide = 'left' | 'right';

export interface DataTableHorizontalNavigationTour {
  /** Clave versionada que evita volver a montar el tour una vez visto. */
  storageKey: string;
  /** Permite desactivar el onboarding sin retirar su configuración. @default true */
  enabled?: boolean;
}

export interface DataTableResponsiveColConfig {
  /** Ancho mínimo del contenedor (en px) para que esta columna sea visible */
  minContainerWidth?: number;
  /**
   * Identificador semántico compartido por columnas que se presentan juntas al responder al ancho.
   */
  groupId?: string;
  /**
   * Prioridad relativa utilizada por consumidores para ordenar la permanencia de columnas.
   */
  priority?: number;
}

export type DataTableRenderCellParams<T extends GridValidRowModel = GridValidRowModel> =
  GridRenderCellParams<T> & {
    /** Indica si una columna específica está actualmente visible en el layout responsivo */
    isFieldVisible?: (field: string) => boolean;
  };

export type DataTableColDef<T extends GridValidRowModel = GridValidRowModel> = Omit<
  GridColDef<T>,
  'renderCell'
> & {
  responsive?: DataTableResponsiveColConfig;
  /** Mantiene la columna visible mientras se navega horizontalmente. */
  pinned?: DataTablePinnedSide;
  /** Calculado internamente por DataTable para apilar columnas fijas. */
  pinnedOffset?: number;
  /** Marca el límite visual entre columnas fijas y desplazables. */
  pinnedBoundary?: boolean;
  renderCell?: (params: DataTableRenderCellParams<T>) => React.ReactNode;
  /** Render específico del encabezado cuando la tabla está agrupada. */
  renderGroupHeader?: (params: { groupRow: VisibleGroupRow<T> }) => React.ReactNode;
};

export interface DataTableGroupDefinition<GroupType extends string = string> {
  type: GroupType;
  title: React.ReactNode;
  /** Indicador visual opcional mostrado junto al título. */
  icon?: React.ReactNode;
  /** Clase Tailwind opcional para el fondo del encabezado del grupo. */
  backgroundClassName?: string;
}

export interface DataTableRowGrouping<T, GroupType extends string = string> {
  /** Resuelve el tipo estable que identifica al grupo de cada fila. */
  getRowType: (row: T) => GroupType;
  /** Define orden, título y presentación de los grupos conocidos. */
  groups: readonly DataTableGroupDefinition<GroupType>[];
  /** Permite colapsar los grupos desde su encabezado. @default true */
  collapsible?: boolean;
  /** Muestra la cantidad de elementos en el separador del grupo. @default false */
  showCount?: boolean;
  /** Oculta el chevron izquierdo del grupo. @default false */
  hideGroupChevron?: boolean;
  /**
   * Muestra los separadores de grupo con los encabezados de columna de la tabla y oculta el encabezado global.
   * @default false
   */
  groupHeadersWithColumns?: boolean;
  withTableHeaders?: boolean;
}

/** Representa una fila visible de datos dentro del viewport aplanado */
export interface VisibleDataRow<T> {
  kind: 'data';
  key: string;
  rowId: string | number;
  item: T;
  depth: number;
  parentKey?: string;
  hasChildren: boolean;
  isExpanded: boolean;
  groupType?: string;
}

/** Representa una fila visible de grupo dentro del viewport aplanado */
export interface VisibleGroupRow<T> {
  kind: 'group';
  key: string;
  groupId: string;
  groupType: string;
  title: React.ReactNode;
  icon?: React.ReactNode;
  backgroundClassName?: string;
  collapsed: boolean;
  collapsible: boolean;
  showCount?: boolean;
  hideGroupChevron?: boolean;
  rowCount: number;
  rows: readonly T[];
}

export type VisibleRow<T> = VisibleDataRow<T> | VisibleGroupRow<T>;

export interface DataTableSlots {
  noRowsOverlay?: React.ComponentType<{ search?: string }>;
  loadingOverlay?: React.ComponentType<unknown>;
}

export interface DataTableProps<T extends GridValidRowModel = GridValidRowModel> {
  rows: T[];
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  getRowId?: (row: T) => string | number;

  virtualization?: DataTableVirtualizationMode;
  getChildren?: (row: T) => readonly T[] | undefined;
  selected?: T | null;
  rowGrouping?: DataTableRowGrouping<T>;
  onRowClick?: (row: T) => void;
  onRowDoubleClick?: (row: T) => void;
  defaultExpanded?: boolean;
  expandedRows?: Record<string, boolean>;
  onExpandedRowsChange?: (
    expanded: Record<string, boolean> | ((prev: Record<string, boolean>) => Record<string, boolean>)
  ) => void;
  expandedRowIds?: ReadonlySet<string | number>;
  onExpandedRowIdsChange?: (ids: ReadonlySet<string | number>) => void;
  rowHeight?: DataTableRowHeight;
  columnHeaderHeight?: number;
  showColumnHeaders?: boolean;
  loading?: boolean;
  loadingVariant?: DataTableLoadingVariant;
  scrollMask?: boolean;
  rowDividers?: boolean;
  disableHorizontalScroll?: boolean;
  /**
   * `viewport` conserva los anchos de columna, oculta la barra horizontal y expone navegación lateral.
   * El desplazamiento nativo por trackpad o Shift + rueda continúa disponible.
   */
  horizontalNavigation?: DataTableHorizontalNavigation;
  /** Onboarding opcional para explicar la navegación lateral la primera vez que existe overflow. */
  horizontalNavigationTour?: DataTableHorizontalNavigationTour;
  /** Desplaza al extremo final cuando se agregan columnas después de la carga inicial. @default false */
  scrollToEndOnColumnAdd?: boolean;
  size?: 'sm' | 'full';
  /** Destaca el encabezado cuando la tabla es la superficie principal de un tab. */
  emphasizedHeader?: boolean;
  className?: string;
  search?: string;
  getRowClassName?: (params: { row: T; id: string | number }) => string;
  groupHeadersWithColumns?: boolean;
  withTableHeaders?: boolean;
  /** Mantiene visible el separador del grupo activo durante el scroll. @default true */
  stickyGroupHeaders?: boolean;
  animated?: boolean;
  slots?: DataTableSlots;
}
