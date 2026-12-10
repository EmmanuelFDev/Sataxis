import { useQueryClient } from '@tanstack/react-query';
import isEqual from 'lodash.isequal';
import { useCallback } from 'react';

export type InvalidationCheck = {
  /** Valor, array o estado anterior */
  previous: unknown;
  /** Valor, array o estado nuevo */
  next: unknown;
  /** QueryKey de React Query que debe ser invalidada si hubo diferencias */
  queryKey: readonly unknown[];
  /** Opcional: clave identificadora ('id') o función para extraer el ID en arrays de objetos */
  idKey?: string | ((item: any) => unknown);
};

/** Normaliza un valor o array de objetos extrayendo su identificador si se especifica idKey */
function normalizeForComparison(val: unknown, idKey?: string | ((item: any) => unknown)): unknown {
  if (!idKey || val == null) return val;
  const getId = typeof idKey === 'function' ? idKey : (item: any) => item?.[idKey];

  if (Array.isArray(val)) {
    return val.map((item) => (typeof item === 'object' && item !== null ? getId(item) : item));
  }
  return typeof val === 'object' && val !== null ? getId(val) : val;
}

/**
 * Hook utilitario genérico para invalidar consultas de React Query
 * únicamente cuando los valores o relaciones evaluadas difieren entre el estado previo y el nuevo.
 */
export function useInvalidateChanges() {
  const queryClient = useQueryClient();

  const invalidateChanges = useCallback(
    async (checks: InvalidationCheck[]): Promise<void> => {
      const tasks: Promise<void>[] = [];

      for (const check of checks) {
        const prevNorm = normalizeForComparison(check.previous, check.idKey);
        const nextNorm = normalizeForComparison(check.next, check.idKey);

        if (!isEqual(prevNorm, nextNorm)) {
          tasks.push(
            queryClient.invalidateQueries({
              queryKey: check.queryKey,
              refetchType: 'active',
            })
          );
        }
      }

      if (tasks.length > 0) {
        await Promise.all(tasks);
      }
    },
    [queryClient]
  );

  return invalidateChanges;
}

export default useInvalidateChanges;
