import { useContext } from 'react';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { DEFAULT_SELECTOR_MAX_HEIGHT } from './heightUtils';

const FULLSCREEN_SELECTOR_MAX_HEIGHT = 520;
const FULLSCREEN_SELECTOR_HEADER_HEIGHT = 40;
const FULLSCREEN_SELECTOR_MIN_HEIGHT = 260;

interface AdaptiveFullscreenSelectorHeightOptions {
  height?: string | number;
  maxHeight?: string | number;
  hasPanelHeader?: boolean;
  /** Cuando true, incluso `maxHeight="auto"` adopta la altura acotada canónica (ej. listados duales virtualizados). */
  capAutoHeight?: boolean;
}

/**
 * En formularios SplitLayout a pantalla completa, los listados flexibles reservan
 * una altura máxima acotada al viewport para evitar desbordes y habilitar scroll interno.
 * Los tamaños numéricos explícitos y los modales conservan su geometría original.
 */
export function useAdaptiveFullscreenSelectorHeight({
  height,
  maxHeight,
  hasPanelHeader = false,
  capAutoHeight = false,
}: AdaptiveFullscreenSelectorHeightOptions): {
  height?: string | number;
  maxHeight?: string | number;
} {
  const splitLayout = useContext(SplitLayoutContext);
  const isFullscreen = Boolean(splitLayout?.isMaximized || splitLayout?.isNavigatedView);
  const isAutoHeight = maxHeight === 'auto';
  const usesFlexibleHeight = maxHeight === undefined
    || maxHeight === '100%'
    || maxHeight === 'h-full'
    || maxHeight === DEFAULT_SELECTOR_MAX_HEIGHT
    || isAutoHeight;

  if (!isFullscreen || height !== undefined || !usesFlexibleHeight) {
    return { height, maxHeight };
  }

  const headerHeight = hasPanelHeader ? FULLSCREEN_SELECTOR_HEADER_HEIGHT : 0;
  const maxCap = FULLSCREEN_SELECTOR_MAX_HEIGHT - headerHeight;
  const minCap = Math.min(FULLSCREEN_SELECTOR_MIN_HEIGHT - headerHeight, maxCap);
  const viewportBudget = hasPanelHeader ? 'calc(100dvh - 21.5rem)' : 'calc(100dvh - 19rem)';
  const fullscreenHeight = `clamp(${minCap}px, ${viewportBudget}, ${maxCap}px)`;

  if (isAutoHeight && !capAutoHeight) {
    return { height: undefined, maxHeight: fullscreenHeight };
  }

  return { height: fullscreenHeight, maxHeight: fullscreenHeight };
}
