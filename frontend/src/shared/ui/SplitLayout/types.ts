import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import type { CSSProperties, ReactNode } from 'react';
import type { CreateActionConfig } from '../Buttons/CreateActionButton';
import type {
  DataTableLoadingVariant,
  DataTableRowHeight,
  DataTableRowGrouping,
} from '../DataTable/DataTable';
import type { SelectionActionOption } from '../SelectionActions/SelectionActions.types';
import type { SplitLayoutMode } from './SplitLayoutContext';
import type { SplitListWidth } from './SplitListView';

export type { SplitLayoutMode, SplitListWidth };

import type { EntityId } from '@/shared/entityId';

export interface SplitLayoutManager<T> {
  selectedItem: T | null;
  selectedId?: EntityId | null;
  isOpen?: boolean;
  isCreating: boolean;
  isEditing?: boolean;
  openView: (item: T) => void | Promise<boolean>;
  openEdit?: (item: T) => void | Promise<boolean>;
  openViewById?: (id: EntityId) => void | Promise<boolean>;
  openEditById?: (id: EntityId) => void | Promise<boolean>;
  closeModal: (force?: boolean) => void | Promise<boolean>;
  openModal?: () => void | Promise<boolean>;
  setSelectedItem?: (item: T | null) => void;
  setSelectedId?: (id: EntityId | null) => void;
  registerBeforeClose?: (fn: (() => Promise<boolean>) | null) => void;
  registerBeforeEdit?: (fn: () => Promise<boolean>) => () => void;
}



export interface ItemNavigationRenderProps<T> {
  hasPrevious: boolean;
  hasNext: boolean;
  onPrevious: () => void;
  onNext: () => void;
  currentIndex: number;
  globalIndex: number;
  total: number;
  page: number;
  pageSize: number;
  currentItem: T | null;
}

export type SplitExpandedMaxWidth =
  | 'compact'      // 672px (max-w-2xl)
  | 'standard'     // 896px (max-w-4xl)
  | 'medium'       // 1024px (max-w-5xl)
  | 'wide'         // 1152px (max-w-6xl)
  | 'extra-wide'   // 1280px (max-w-7xl)
  | 'full'         // 100%
  | 'sm'
  | 'md'
  | 'lg'
  | 'xl'
  | '2xl'
  | '3xl'
  | '4xl'
  | '5xl'
  | '6xl'
  | '7xl'
  | number         // e.g. 800, 1000, 1200 (en px)
  | (string & {});

export const EXPANDED_MAX_WIDTH_PRESETS: Record<string, string> = {
  compact: 'max-w-2xl',
  standard: 'max-w-4xl',
  medium: 'max-w-5xl',
  wide: 'max-w-6xl',
  'extra-wide': 'max-w-7xl',
  full: 'max-w-full',
  sm: 'max-w-screen-sm',
  md: 'max-w-md',
  lg: 'max-w-lg',
  xl: 'max-w-xl',
  '2xl': 'max-w-2xl',
  '3xl': 'max-w-3xl',
  '4xl': 'max-w-4xl',
  '5xl': 'max-w-5xl',
  '6xl': 'max-w-6xl',
  '7xl': 'max-w-7xl',
};

export type SplitModalHeight =
  | 'auto'         // Se adapta al contenido (max-h-[90vh])
  | 'extraSmall'  // h-[32vh] min-h-[300px] max-h-[40vh]
  | 'xs'           // h-[37vh] min-h-[320px] max-h-[50vh]
  | 'small'
  | 'compact'      // h-[64vh] min-h-[440px] max-h-[72vh]
  | 'medium'       // h-[78vh] min-h-[520px] max-h-[86vh]
  | 'standard'     // h-[82vh] min-h-[540px] max-h-[90vh] (default para ABMs y Tabs)
  | 'tall'         // h-[88vh] min-h-[620px] max-h-[92vh]
  | 'full'         // h-[92vh] min-h-[700px] max-h-[96vh]
  | number         // e.g. 600, 700 (en px)
  | (string & {});

export const MODAL_HEIGHT_PRESETS: Record<string, string> = {
  auto: 'max-h-[90vh]',
  extraSmall: 'h-[45vh] min-h-[300px] max-h-[45vh]',
  xs: 'h-[50vh] min-h-[400px] max-h-[60vh]',
  small: 'h-[55vh] min-h-[400px] max-h-[60vh]',
  compact: 'h-[58vh] min-h-[440px] max-h-[72vh]',
  medium: 'h-[78vh] min-h-[520px] max-h-[86vh]',
  standard: 'h-[82vh] min-h-[540px] max-h-[90vh]',
  tall: 'h-[88vh] min-h-[620px] max-h-[92vh]',
  full: 'h-[92vh] min-h-[700px] max-h-[96vh]',
};

export function resolveModalHeight(value?: SplitModalHeight): {
  className?: string;
  style?: CSSProperties;
} {
  if (typeof value === 'number') {
    return { style: { height: `${value}px`, maxHeight: '92vh' } };
  }
  if (!value || value === 'standard') {
    return { className: MODAL_HEIGHT_PRESETS.standard };
  }
  if (MODAL_HEIGHT_PRESETS[value]) {
    return { className: MODAL_HEIGHT_PRESETS[value] };
  }
  return { className: value };
}

export type SplitModalMinHeight =
  | 'extraSmall' // min(max(300px, 45vh), 90vh)
  | 'xs'         // min(max(400px, 50vh), 90vh)
  | 'small'      // min(max(400px, 55vh), 90vh)
  | 'compact'    // min(max(440px, 58vh), 90vh)
  | 'medium'     // min(max(520px, 78vh), 90vh)
  | 'standard'   // min(max(540px, 82vh), 90vh)
  | 'tall'       // min(max(620px, 88vh), 90vh)
  | 'full'       // 90vh
  | number       // e.g. 560 (en px, acotado a 90vh)
  | (string & {});

export const MODAL_MIN_HEIGHT_PRESETS: Record<string, string> = {
  extraSmall: 'min(max(300px, 45vh), 90vh)',
  xs: 'min(max(400px, 50vh), 90vh)',
  small: 'min(max(400px, 55vh), 90vh)',
  compact: 'min(max(480px, 58vh), 90vh)',
  medium: 'min(max(520px, 78vh), 90vh)',
  standard: 'min(max(540px, 82vh), 90vh)',
  tall: 'min(max(620px, 88vh), 90vh)',
  full: '90vh',
};

export function resolveModalMinHeight(value?: SplitModalMinHeight): {
  className?: string;
  style?: CSSProperties;
} {
  if (value === undefined || value === null || value === '') {
    return {};
  }
  if (typeof value === 'number') {
    if (!Number.isFinite(value) || value <= 0) return {};
    return { style: { minHeight: `min(${value}px, 90vh)` } };
  }
  const trimmed = value.trim();
  if (!trimmed) return {};
  if (MODAL_MIN_HEIGHT_PRESETS[trimmed]) {
    return { style: { minHeight: MODAL_MIN_HEIGHT_PRESETS[trimmed] } };
  }
  if (trimmed.startsWith('min-h-')) {
    return { className: trimmed };
  }
  if (/^(min|max|clamp|calc)\(/i.test(trimmed)) {
    return { style: { minHeight: trimmed } };
  }
  return { style: { minHeight: `min(${trimmed}, 90vh)` } };
}

export type SplitModalWidth =
  | 'sm'
  | 'md'
  | 'lg'
  | 'xl'
  | '2xl'
  | '3xl'
  | '4xl'
  | '5xl'
  | '6xl'
  | '7xl'
  | 'compact'      // max-w-2xl
  | 'standard'     // max-w-3xl
  | 'medium'       // max-w-4xl
  | 'wide'         // max-w-5xl
  | 'extra-wide'   // max-w-6xl
  | 'full'         // max-w-full
  | number         // e.g. 700 (en px)
  | (string & {});

export const MODAL_WIDTH_PRESETS: Record<string, string> = {
  sm: 'max-w-screen-sm',
  md: 'max-w-md',
  lg: 'max-w-lg',
  xl: 'max-w-xl',
  '2xl': 'max-w-2xl',
  '3xl': 'max-w-3xl',
  '4xl': 'max-w-4xl',
  '5xl': 'max-w-5xl',
  '6xl': 'max-w-6xl',
  '7xl': 'max-w-7xl',
  compact: 'max-w-2xl',
  standard: 'max-w-3xl',
  medium: 'max-w-4xl',
  wide: 'max-w-5xl',
  'extra-wide': 'max-w-6xl',
  full: 'max-w-full',
};

export function resolveModalWidth(value?: SplitModalWidth): {
  className?: string;
  style?: CSSProperties;
} {
  if (typeof value === 'number') {
    return { style: { maxWidth: `${value}px`, width: '100%' } };
  }
  if (!value) {
    return { className: MODAL_WIDTH_PRESETS.wide };
  }
  if (MODAL_WIDTH_PRESETS[value]) {
    return { className: MODAL_WIDTH_PRESETS[value] };
  }
  return { className: value };
}

export function resolveExpandedMaxWidth(value?: SplitExpandedMaxWidth): {
  className?: string;
  style?: CSSProperties;
} {
  if (typeof value === 'number') {
    return { style: { maxWidth: `${value}px` } };
  }
  if (!value) {
    return { className: 'max-w-4xl' };
  }
  return { className: EXPANDED_MAX_WIDTH_PRESETS[value] ?? value };
}

export type SplitDrawerWidth =
  | 'xs'           // 400px (25rem)
  | 'sm'           // 480px (30rem)
  | 'compact'      // 520px (32.5rem)
  | 'md'           // 600px (37.5rem)
  | 'standard'     // 680px (42.5rem)
  | 'lg'           // 768px (48rem)
  | 'medium'       // 768px (48rem)
  | 'wide'         // 880px (55rem)
  | 'xl'           // 960px (60rem)
  | 'extra-wide'   // 1056px (66rem)
  | '2xl'          // 1056px (66rem)
  | number         // e.g. 520 (en px)
  | (string & {}); // e.g. '500px', '32rem'

export const DRAWER_WIDTH_PRESETS: Record<string, { css: string; px: number }> = {
  xs: { css: '25rem', px: 400 },
  sm: { css: '30rem', px: 480 },
  compact: { css: '32.5rem', px: 520 },
  md: { css: '37.5rem', px: 600 },
  standard: { css: '42.5rem', px: 680 },
  lg: { css: '48rem', px: 768 },
  medium: { css: '48rem', px: 768 },
  wide: { css: '55rem', px: 880 },
  xl: { css: '60rem', px: 960 },
  'extra-wide': { css: '66rem', px: 1056 },
  '2xl': { css: '66rem', px: 1056 },
};

export function resolveDrawerWidth(value?: SplitDrawerWidth): { css: string; px: number } {
  if (typeof value === 'number') {
    return { css: `${value}px`, px: value };
  }
  if (!value) {
    return { css: '48rem', px: 768 };
  }
  if (DRAWER_WIDTH_PRESETS[value]) {
    return DRAWER_WIDTH_PRESETS[value];
  }
  const parsedPx = parseFloat(value);
  const px = value.endsWith('rem') ? parsedPx * 16 : Number.isFinite(parsedPx) ? parsedPx : 768;
  return { css: value, px };
}

export interface SplitLayoutQuery<T> {
  items: T[];
  total: number;
  totalCount?: number;
  onClearFilters?: () => void;
  hasActiveFilters?: boolean;
  page: number;
  pageSize: number;
  loading?: boolean;
  /** Variante visual de carga de la tabla. @default 'skeleton' */
  loadingVariant?: DataTableLoadingVariant;
  /** Habilita una máscara dinámica de scroll en la tabla del panel lateral. */
  scrollMask?: boolean;
  search?: string;
  setSearch?: (val: string) => void;
  setPage?: (page: number, pageSize: number) => void;
  refresh?: () => void;
}

export interface SplitLayoutProps<T extends GridValidRowModel> {
  /** Abre sólo el editor modal, por ejemplo desde la ficha de otra entidad. */
  detailOnly?: boolean;
  /** Enlace directo a un hook de consulta (e.g. useLabItemsQuery) */
  query?: SplitLayoutQuery<T>;

  rows?: T[];
  columns: GridColDef<T>[];
  /** Columnas opcionales especializadas para cuando la vista está expandida (modo auditoría / tabla ancha) */
  expandedColumns?: GridColDef<T>[];
  /** Columnas opcionales especializadas para cuando la vista está contraída (modo triage / panel lateral) */
  compactColumns?: GridColDef<T>[];
  getRowId: (row: T) => string | number;
  total?: number;
  /** Cantidad total de registros sin filtros aplicados */
  totalCount?: number;
  /** Callback para limpiar los filtros */
  onClearFilters?: () => void;
  /**
   * Indica si hay filtros reales activos más allá del filtro de estado por defecto.
   * Cuando es `false` (o `undefined`), el aviso de ítems ocultos por filtros no se muestra
   * aunque `hiddenCount > 0`, evitando que el filtro de estado predeterminado
   * (ej. 'Activos') se interprete como un filtro activo.
   */
  hasActiveFilters?: boolean;
  /** Nombre singular de la entidad (ej: 'tarea') */
  entitySingular?: string;
  /** Nombre plural de la entidad (ej: 'tareas') */
  entityPlural?: string;
  page?: number;
  pageSize?: number;
  pageSizeOptions?: readonly number[];
  onPageChange?: (page: number, pageSize: number) => void;

  /** Manager opcional que simplifica la sincronización de selección y alta */
  manager?: SplitLayoutManager<T>;

  selected?: T | null;
  onSelect?: (item: T | null) => void;
  /** Slot de edición / detalle del ítem seleccionado */
  editSlot?: ReactNode | ((item: T, isEditing: boolean) => ReactNode);
  /** Alias de compatibilidad para editSlot */
  detailSlot?: ReactNode | ((item: T, isEditing: boolean) => ReactNode);
  createSlot?: ReactNode | (() => ReactNode);
  /**
   * Activa la acción de alta en el encabezado propio del layout.
   * El contenido continúa definido por `createSlot` y la apertura por `manager.openModal`.
   * Si se omite, no se agrega ninguna acción automáticamente.
   */
  createAction?: CreateActionConfig;
  isCreating?: boolean;
  onCloseCreate?: () => void;
  editTitle?: ReactNode;
  /** Alias de compatibilidad para editTitle */
  detailTitle?: ReactNode;
  createTitle?: ReactNode;
  refreshSlot?: ReactNode;

  /** Título de la tabla o panel */
  title?: string;
  /** Alias de compatibilidad para title */
  headerLabel?: string;

  listWidth?: SplitListWidth;
  pageHeader?: ReactNode;
  search?: string;
  onSearchChange?: (value: string) => void;
  searchPlaceholder?: string;
  rowSpacing?: number;
  /** Controla los divisores de fila exclusivamente en el listado lateral del modo panel. */
  panelRowDividers?: boolean;
  /** Altura fija de fila o automática según su contenido. */
  rowHeight?: DataTableRowHeight;
  /**
   * Activa animaciones fluidas en columnas y celdas mediante Framer Motion
   * al abrir/cerrar paneles laterales o adaptar columnas responsive.
   * Si no se especifica, se activa automáticamente cuando las columnas
   * tienen configuración responsive de breakpoints.
   * @default true si hay columnas responsive, false en caso contrario
   */
  animated?: boolean;
  /**
   * Cuando es true, desactiva el scroll horizontal y ajusta la tabla al 100% del contenedor padre.
   * Si las columnas tienen configuración `responsive` (breakpoints), se filtran/adaptan según el ancho del contenedor.
   * @default false
   */
  disableHorizontalScroll?: boolean;
  /** Función opcional para aplicar clases CSS dinámicas a una fila */
  getRowClassName?: (params: { row: T; id: string | number }) => string;
  /** Callback opcional al hacer click en una fila. Retornar false previene la selección o apertura. */
  onRowClick?: (row: T) => boolean | void;

  /** Slot semántico para buscador personalizado */
  searchSlot?: ReactNode;

  /** Slot semántico para filtros */
  filterSlot?: ReactNode;
  /** Presentación de la barra de filtros cuando la lista vive dentro de un tab edge-to-edge. */
  filterBarVariant?: 'default' | 'tab-header';
  /** Alias de compatibilidad para filterSlot */
  leftSlot?: ReactNode;

  /** Slot semántico para acciones y herramientas */
  actionsSlot?: ReactNode;
  /** Alias de compatibilidad para actionsSlot */
  rightSlot?: ReactNode;
  /** Acción persistente de la página que debe convivir con las acciones proyectadas al breadcrumb. */
  breadcrumbActionsSlot?: ReactNode;

  filterBar?: ReactNode;
  filterBarLeft?: ReactNode;
  filterBarRight?: ReactNode;
  showListHeader?: boolean;
  showColumnHeaders?: boolean;
  loading?: boolean;
  /** Variante visual de carga de la tabla. @default 'skeleton' */
  loadingVariant?: DataTableLoadingVariant;
  /** Habilita una máscara dinámica de scroll en la tabla del panel lateral. */
  scrollMask?: boolean;
  listHeaderActions?: ReactNode;
  /** Modo estructural de layout: 'modal' | 'drawer' | 'split' | 'split-full' | 'fullscreen' | 'panel' */
  layoutMode?: SplitLayoutMode;
  paginationMode?: 'minimal' | 'normal';
  onExpandNavigate?: (selectedItem: T) => void;
  expandedMaxWidth?: SplitExpandedMaxWidth;
  /**
   * Altura configurable para el modo modal. Usar `standard` en formularios
   * asíncronos o con pestañas para evitar saltos de tamaño; reservar `auto`
   * para contenido breve, síncrono y de una sola sección (o combinarlo con `modalMinHeight`).
   */
  modalHeight?: SplitModalHeight;
  /**
   * Altura mínima opcional para el modo modal. Pensada especialmente para
   * combinarse con `modalHeight="auto"`: garantiza un piso estable de altura
   * y permite que el modal crezca naturalmente con su contenido hasta `90vh`.
   * Acepta presets (`'compact'`, `'medium'`, `'standard'`, `'tall'`, etc.),
   * un número en píxeles (ej. `560`) o una cadena CSS / clase `min-h-*`.
   */
  modalMinHeight?: SplitModalMinHeight;
  /**
   * Ancho máximo configurable para el cuadro de diálogo en modo modal ('modal').
   * Desacopla el ancho del modal respecto a `expandedMaxWidth` (que aplica
   * exclusivamente a la vista expandida / navegada a pantalla completa).
   * @default 'wide' (max-w-5xl) o preset configurado
   */
  modalWidth?: SplitModalWidth;
  /** Permite ocultar la acción de expandir cuando el detalle debe conservarse como modal. */
  showDetailExpandButton?: boolean;
  /**
   * Ancho por defecto del panel lateral cuando layoutMode='drawer'.
   * Puede ser un preset ('xs', 'sm', 'compact', 'md', 'standard', 'lg', 'wide', 'xl', 'extra-wide'),
   * un número en píxeles (ej. 520) o una cadena CSS (ej. '34rem').
   * @default 'lg' / '48rem' (768px)
   */
  drawerWidth?: SplitDrawerWidth;
  /**
   * Clave única para persistir el tamaño redimensionado del drawer en localStorage.
   * Si no se especifica, se deriva automáticamente de `entitySingular`, `entityPlural`
   * o la ruta URL actual, aislando el tamaño entre diferentes pantallas y entidades.
   */
  drawerStorageKey?: string;
  /**
   * Indica si el formulario o detalle interno contiene pestañas (Tabs) por diseño.
   * Cuando es `true`, elimina el borde inferior y el padding inferior del encabezado del modal/drawer,
   * y remueve el padding superior del contenido, para que las pestañas se integren homogéneamente.
   * @default false
   */
  hasTabs?: boolean;
  /** Controla explícitamente el borde inferior del encabezado del panel/modal de detalle */
  detailHeaderBorder?: boolean;
  /** Controla explícitamente el padding inferior del encabezado del panel/modal de detalle */
  detailHeaderNoBottomPadding?: boolean;
  /** Clase CSS adicional para el encabezado del panel/modal de detalle */
  detailHeaderClassName?: string;
  /** Altura manual del encabezado del panel/modal de detalle (número en px o string CSS) */
  detailHeaderHeight?: number | string;
  /** Agrupa visualmente las filas por tipo sin convertirlas en una jerarquía. */
  rowGrouping?: DataTableRowGrouping<T>;
  /** Función pura y fuertemente tipada para obtener los hijos de un nodo */
  getChildren?: (row: T) => readonly T[] | undefined;
  /** Título accesible o texto representativo del ítem */
  getItemTitle?: (row: T) => string;
  /** Si debe mostrar la paginación inferior. Por defecto true. En árboles completos se define en false. */
  showPagination?: boolean;
  /** IDs de filas expandidas (controlado) */
  expandedRowIds?: ReadonlySet<string | number>;
  /** Callback al cambiar las filas expandidas (controlado) */
  onExpandedRowIdsChange?: (ids: ReadonlySet<string | number>) => void;
  /** Si las filas hijas deben iniciar expandidas por defecto */
  defaultExpanded?: boolean;

  /**
   * Habilita la navegación secuencial (Anterior / Siguiente) entre registros.
   * @default true
   */
  enableItemNavigation?: boolean;
  /**
   * Si es true, renderiza las flechas de navegación también en el header del panel (Drawer/Modal/Split).
   * @default false
   */
  showNavigationInDetailHeader?: boolean;
  /**
   * Si es true, muestra la cadena de ancestros completa (Padre / Hijo / Nieto) en el breadcrumb de pantalla completa.
   * @default true
   */
  showHierarchyBreadcrumbs?: boolean;
  /** Callback opcional para interceptar la navegación al registro anterior */
  onNavigatePrevious?: (prevItem: T) => void | Promise<boolean>;
  /** Callback opcional para interceptar la navegación al registro siguiente */
  onNavigateNext?: (nextItem: T) => void | Promise<boolean>;
  /** Render prop opcional para personalizar los controles de navegación (Principio Open/Closed) */
  renderItemNavigation?: (props: ItemNavigationRenderProps<T>) => ReactNode;
  /** Habilita la selección múltiple por lote en la tabla */
  enableMultiSelection?: boolean;
  /**
   * Si debe inyectar la columna visual de checkboxes en la tabla.
   * Si se define en false, la selección múltiple continúa operativa (mediante Shift+clic, teclado o selección controlada) sin mostrar la columna de checkboxes.
   * @default true cuando enableMultiSelection está activo
   */
  showSelectionColumn?: boolean;
  /** IDs seleccionados en la selección por lote (controlado) */
  selectedBatchIds?: (string | number)[];
  /** Callback al cambiar los IDs seleccionados por lote */
  onSelectedBatchIdsChange?: (ids: (string | number)[]) => void;
  /** Predicado opcional para determinar si un ítem puede ser seleccionado */
  isRowSelectable?: (item: T) => boolean;
  /** Razón opcional por la que el ítem no puede ser seleccionado (para tooltip accesible) */
  getRowSelectableReason?: (item: T) => string | undefined;
  /** Acciones contextuales flotantes fijadas en bottom-center */
  selectionActions?:
  | SelectionActionOption[]
  | ((context: {
    selectedIds: (string | number)[];
    selectedItems: T[];
    clearSelection: () => void;
  }) => SelectionActionOption[]);
  /**
   * Modo de visualización de las acciones de selección en lote:
   * - 'floating': Barra flotante al pie de la pantalla (por defecto).
   * - 'context-header-menu': Menú contextual `•••` junto al título de la cabecera/panel (estilo Linear).
   * - 'both': Ambas superficies disponibles en simultáneo.
   * @default 'floating'
   */
  selectionActionsDisplay?: 'floating' | 'context-header-menu' | 'both';
  /** Lado preferido de apertura del menú contextual de acciones por lote. */
  selectionActionsMenuSide?: 'top' | 'right' | 'bottom' | 'left';
  /**
   * Comportamiento de la selección múltiple con Shift:
   * - 'smart-replace': La selección por rango con Shift reemplaza la selección por el grupo actual.
   * - 'accumulative': La selección por rango acumula elementos con los de otras páginas.
   * @default 'smart-replace'
   */
  selectionBehavior?: 'smart-replace' | 'accumulative';
  /** Acciones secundarias en el submenú de SelectionActions */
  moreSelectionActions?:
  | SelectionActionOption[]
  | ((context: {
    selectedIds: (string | number)[];
    selectedItems: T[];
    clearSelection: () => void;
  }) => SelectionActionOption[]);
  /** Etiqueta personalizada del botón de acciones agrupadas cuando hay más de una acción (por defecto 'Acciones') */
  selectionActionsButtonLabel?: string;
  /** Si true, cuando hay más de una acción las agrupa en un botón que abre el CommandDialog (por defecto true) */
  collapseSelectionActionsToCommand?: boolean;
}

export function getItemTitle(item: any): string {
  if (!item) return '';
  return item.objectName || item.name || item.title || item.label || item.displayName || '';
}

export function getHierarchyPath<T>(
  items: T[],
  target: T | null,
  getRowId: (row: T) => string | number,
  getChildren?: (row: T) => readonly T[] | undefined
): T[] {
  if (!target || !items || items.length === 0) return [];
  const targetId = getRowId(target);
  if (!getChildren) return [target];

  function findPath(nodes: readonly T[], currentPath: T[]): T[] | null {
    for (const node of nodes) {
      const newPath = [...currentPath, node];
      if (getRowId(node) === targetId) {
        return newPath;
      }
      const children = getChildren ? getChildren(node) : undefined;
      if (Array.isArray(children) && children.length > 0) {
        const found = findPath(children, newPath);
        if (found) return found;
      }
    }
    return null;
  }

  return findPath(items, []) || [target];
}
