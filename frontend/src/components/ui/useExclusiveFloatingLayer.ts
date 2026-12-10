import * as React from 'react';

interface ActiveFloatingLayer {
  id: symbol;
  close: () => void;
}

let activeFloatingLayer: ActiveFloatingLayer | null = null;

const ExclusiveFloatingLayerContext = React.createContext<symbol | null>(null);

function deactivateFloatingLayer(id: symbol) {
  if (activeFloatingLayer?.id === id) activeFloatingLayer = null;
}

function activateFloatingLayer(id: symbol, close: () => void) {
  if (activeFloatingLayer?.id === id) {
    activeFloatingLayer = { id, close };
    return;
  }

  const previousLayer = activeFloatingLayer;
  activeFloatingLayer = { id, close };
  previousLayer?.close();
}

export interface ExclusiveFloatingLayerProps {
  open?: boolean;
  defaultOpen?: boolean;
  onOpenChange?: (open: boolean) => void;
}

export function ExclusiveFloatingLayerProvider({ id, children }: { id: symbol; children: React.ReactNode }) {
  return React.createElement(ExclusiveFloatingLayerContext.Provider, { value: id }, children);
}

export function useShouldSuppressFloatingLayerAutoFocus() {
  const id = React.useContext(ExclusiveFloatingLayerContext);
  return React.useCallback(
    () => id !== null && activeFloatingLayer !== null && activeFloatingLayer.id !== id,
    [id],
  );
}

/**
 * Mantiene una sola superficie flotante raíz abierta en la aplicación.
 * Los submenús no usan este hook y pueden convivir con su menú padre.
 */
export function useExclusiveFloatingLayer({
  open: controlledOpen,
  defaultOpen = false,
  onOpenChange,
}: ExclusiveFloatingLayerProps) {
  const idRef = React.useRef(Symbol('sataxis-floating-layer'));
  const isControlledRef = React.useRef(controlledOpen !== undefined);
  const onOpenChangeRef = React.useRef(onOpenChange);
  const [uncontrolledOpen, setUncontrolledOpen] = React.useState(defaultOpen);
  const resolvedOpen = controlledOpen ?? uncontrolledOpen;
  const openRef = React.useRef(resolvedOpen);

  isControlledRef.current = controlledOpen !== undefined;
  onOpenChangeRef.current = onOpenChange;
  openRef.current = resolvedOpen;

  const close = React.useCallback(() => {
    if (!openRef.current) return;

    openRef.current = false;
    if (!isControlledRef.current) setUncontrolledOpen(false);
    onOpenChangeRef.current?.(false);
    deactivateFloatingLayer(idRef.current);
  }, []);

  const handleOpenChange = React.useCallback((nextOpen: boolean) => {
    if (openRef.current === nextOpen) return;

    openRef.current = nextOpen;
    if (!isControlledRef.current) setUncontrolledOpen(nextOpen);
    onOpenChangeRef.current?.(nextOpen);

    if (nextOpen) activateFloatingLayer(idRef.current, close);
    else deactivateFloatingLayer(idRef.current);
  }, [close]);

  React.useEffect(() => {
    if (resolvedOpen) activateFloatingLayer(idRef.current, close);
    else deactivateFloatingLayer(idRef.current);
  }, [close, resolvedOpen]);

  React.useEffect(() => () => deactivateFloatingLayer(idRef.current), []);

  return { id: idRef.current, open: resolvedOpen, onOpenChange: handleOpenChange };
}
