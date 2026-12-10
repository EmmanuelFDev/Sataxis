import { useContext, useLayoutEffect } from 'react';
import type { EntityId } from '@/shared/entityId';
import { SplitLayoutContext } from './SplitLayoutContext';

/** Publica sólo la etiqueta del detalle autoritativo, sin reemplazar el borrador. */
export function useDetailTitle(id: EntityId | null | undefined, title: string | null | undefined) {
  const setDetailTitle = useContext(SplitLayoutContext)?.setDetailTitle;
  useLayoutEffect(() => {
    if (!id || !title) return;
    setDetailTitle?.({ id, title });
    return () => setDetailTitle?.(null);
  }, [id, title, setDetailTitle]);
}
