import type { GridValidRowModel } from '@mui/x-data-grid';
import { CreateDetailPanel } from './CreateDetailPanel';
import { DetailHeaderToolbar } from './DetailHeaderToolbar';
import { DetailPanel } from './DetailPanel';
import { DetailProperties } from './DetailProperties';
import { EditableDetailPanel } from './EditableDetailPanel';
import { DetailActions, SplitHeaderButton } from './SplitHeaderButton';
import { PanelSplitLayout } from './layouts/PanelSplitLayout';
import { DrawerSplitLayout } from './layouts/DrawerSplitLayout';
import { InlineSplitLayout } from './layouts/InlineSplitLayout';
import { ModalSplitLayout } from './layouts/ModalSplitLayout';
import { FullscreenSplitLayout } from './layouts/FullscreenSplitLayout';
import type {
  SplitLayoutProps,
  SplitLayoutManager,
  ItemNavigationRenderProps,
  SplitExpandedMaxWidth,
  SplitModalHeight,
  SplitModalMinHeight,
  SplitModalWidth,
  SplitLayoutMode,
  SplitListWidth,
} from './types';
import {
  EXPANDED_MAX_WIDTH_PRESETS,
  MODAL_HEIGHT_PRESETS,
  MODAL_MIN_HEIGHT_PRESETS,
  MODAL_WIDTH_PRESETS,
  resolveModalHeight,
  resolveModalMinHeight,
  resolveModalWidth,
  resolveExpandedMaxWidth,
  getItemTitle,
  getHierarchyPath,
  DRAWER_WIDTH_PRESETS,
  resolveDrawerWidth,
  type SplitDrawerWidth,
} from './types';

// Re-exports de contratos y tipos
export type {
  SplitLayoutProps,
  SplitLayoutManager,
  ItemNavigationRenderProps,
  SplitExpandedMaxWidth,
  SplitModalHeight,
  SplitModalMinHeight,
  SplitModalWidth,
  SplitDrawerWidth,
  SplitLayoutMode,
  SplitListWidth,
};

export {
  EXPANDED_MAX_WIDTH_PRESETS,
  MODAL_HEIGHT_PRESETS,
  MODAL_MIN_HEIGHT_PRESETS,
  MODAL_WIDTH_PRESETS,
  DRAWER_WIDTH_PRESETS,
  resolveModalHeight,
  resolveModalMinHeight,
  resolveModalWidth,
  resolveExpandedMaxWidth,
  resolveDrawerWidth,
  getItemTitle,
  getHierarchyPath,
};

/**
 * Despachador Declarativo y Elegante de SplitLayout (Patrón Fachada / Estrategia).
 * Delega la renderización en layouts especializados de responsabilidad única (SOLID / Clean Architecture).
 */
export function SplitLayout<T extends GridValidRowModel>(props: SplitLayoutProps<T>) {
  const mode = props.layoutMode ?? 'split';

  switch (mode) {
    case 'panel':
    case 'table-panel':
      return <PanelSplitLayout<T> {...props} />;
    case 'drawer':
      return <DrawerSplitLayout<T> {...props} />;
    case 'modal':
      return <ModalSplitLayout<T> {...props} />;
    case 'fullscreen':
      return <FullscreenSplitLayout<T> {...props} />;
    case 'split':
    case 'split-full':
    default:
      return <InlineSplitLayout<T> {...props} />;
  }
}

// Sub-componentes del sistema de diseño acoplados por convención y compatibilidad
SplitLayout.Detail = DetailPanel;
SplitLayout.Properties = DetailProperties;
SplitLayout.HeaderToolbar = DetailHeaderToolbar;
SplitLayout.CreateDetail = CreateDetailPanel;
SplitLayout.EditableDetail = EditableDetailPanel;
SplitLayout.DetailActions = DetailActions;
SplitLayout.HeaderButton = SplitHeaderButton;

export default SplitLayout;
