import { Maximize2, Minimize2, X } from 'lucide-react';
import React, { type ReactNode } from 'react';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { SplitHeaderButton } from './SplitHeaderButton';
import type { SplitLayoutMode } from './SplitLayoutContext';

export interface DetailHeaderToolbarProps {
  detailActions?: ReactNode;
  navigationSlot?: ReactNode;
  isMaximized?: boolean;
  layoutMode?: SplitLayoutMode;
  showExpandButton?: boolean;
  onToggleExpand: () => void;
  onClose: () => void;
  renderCloseButton?: (defaultButton: React.ReactElement) => ReactNode;
}

export function DetailHeaderToolbar({
  detailActions,
  navigationSlot,
  isMaximized = false,
  layoutMode = 'split',
  showExpandButton = true,
  onToggleExpand,
  onClose,
  renderCloseButton,
}: DetailHeaderToolbarProps) {
  const isFullScreenTarget =
    layoutMode === 'fullscreen' ||
    layoutMode === 'modal' ||
    layoutMode === 'split-full';

  const expandTitle =
    layoutMode === 'drawer'
      ? isMaximized
        ? 'Restaurar ancho del panel'
        : 'Expandir panel'
      : isFullScreenTarget
      ? 'Ver a pantalla completa'
      : isMaximized
        ? 'Restaurar vista dividida'
        : 'Expandir al 100%';

  const defaultCloseButton = (
    <SplitHeaderButton onClick={onClose} aria-label="Cerrar detalle">
      <X size={16} />
    </SplitHeaderButton>
  );

  const closeButtonNode = renderCloseButton ? renderCloseButton(defaultCloseButton) : defaultCloseButton;

  return (
    <div className="flex items-center gap-1.5 shrink-0">
      {detailActions}
      {detailActions && <div className="w-[1px] h-4 bg-slate-200 mx-0.5" />}
      {navigationSlot}
      {navigationSlot && <div className="w-[1px] h-4 bg-slate-200 mx-0.5" />}
      {showExpandButton && (
        <UiTooltip text={expandTitle} side="bottom">
          <SplitHeaderButton onClick={onToggleExpand} aria-label={expandTitle}>
            {isMaximized ? <Minimize2 size={16} /> : <Maximize2 size={16} />}
          </SplitHeaderButton>
        </UiTooltip>
      )}
      <UiTooltip text="Cerrar detalle" side="bottom">
        {closeButtonNode}
      </UiTooltip>
    </div>
  );
}
