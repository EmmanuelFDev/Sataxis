import { useContext, useEffect, useRef } from 'react';
import type { UseQueryResult } from '@tanstack/react-query';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { useFreshDetailRead } from './useFreshDetailRead';

/** Exige lectura fresca al abrir y fija lo mostrado al pasar a edición, sin otra petición. */
export function useFreshDetailForEdit<T extends { id: string } | null>(id: string, query: UseQueryResult<T, Error>) {
  const fresh = useFreshDetailRead(id, query);
  const mounted = useRef(true);
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; }; }, []);

  async function beginEdit(prepare: (item: NonNullable<T>) => void, setEditing: (value: boolean) => void,
    blocked: (item: NonNullable<T>) => boolean) {
    const item = fresh.data;
    if (!mounted.current || !item || query.isError || query.isRefetchError || blocked(item)) return false;
    prepare(item);
    setEditing(true);
    return true;
  }

  return {
    item: fresh.data,
    isLoading: fresh.isLoading,
    isError: fresh.isError,
    beginEdit,
  };
}

/** Coordina el mismo control cuando la navegación externa pide editar la ficha abierta. */
export function useFreshExternalEdit<T>(
  beginEdit: (prepare: (item: T) => void, setEditing: (value: boolean) => void, blocked: (item: T) => boolean) => Promise<boolean>,
  prepare: (item: T) => void,
  blocked: (item: T) => boolean,
) {
  const register = useContext(SplitLayoutContext)?.registerBeforeEdit;
  const current = useRef({ beginEdit, prepare, blocked });
  current.current = { beginEdit, prepare, blocked };
  useEffect(() => register?.(() => current.current.beginEdit(current.current.prepare, () => {}, current.current.blocked)), [register]);
}
