import { useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import type { EntityId } from '../entityId';
import {
  patchDomainDetail,
  patchDomainList,
  removeDomainItem,
  upsertDomainItem,
  type ItemMatcher,
  type ItemUpdater,
} from '../utils/domainCachePatch';

/**
 * Hook centralizado para manipular y parchear granularmente entidades y listados en caché de React Query.
 * Permite actualizar datos en 0ms y 0 llamadas de red cuando la mutación ya conoce el resultado.
 *
 * @example
 * ```ts
 * const { patchList, upsertItem, removeItem } = usePatchDomainCache();
 *
 * // Al editar una persona, actualizar en vivo su nombre en la tabla de responsables:
 * patchList<ResponsibleRow>(
 *   QUERY_KEYS.responsibles.all,
 *   (row) => row.personId === savedPerson.id,
 *   (row) => ({ ...row, personName: savedPerson.displayName })
 * );
 * ```
 */
export function usePatchDomainCache() {
  const queryClient = useQueryClient();

  const patchList = useCallback(
    <T extends Record<string, any>>(
      queryKey: readonly unknown[],
      matcher: ItemMatcher<T> | EntityId,
      updater: ItemUpdater<T> | Partial<T>
    ) => {
      patchDomainList<T>(queryClient, queryKey, matcher, updater);
    },
    [queryClient]
  );

  const upsertItem = useCallback(
    <T extends Record<string, any>>(
      queryKey: readonly unknown[],
      item: T,
      idKey: keyof T = 'id' as keyof T
    ) => {
      upsertDomainItem<T>(queryClient, queryKey, item, idKey);
    },
    [queryClient]
  );

  const removeItem = useCallback(
    <T extends Record<string, any>>(
      queryKey: readonly unknown[],
      idToRemove: EntityId,
      idKey: keyof T = 'id' as keyof T
    ) => {
      removeDomainItem<T>(queryClient, queryKey, idToRemove, idKey);
    },
    [queryClient]
  );

  const patchDetail = useCallback(
    <T extends Record<string, any>>(
      queryKey: readonly unknown[],
      patch: Partial<T> | ItemUpdater<T>
    ) => {
      patchDomainDetail<T>(queryClient, queryKey, patch);
    },
    [queryClient]
  );

  return {
    patchList,
    upsertItem,
    removeItem,
    patchDetail,
    queryClient,
  };
}

export default usePatchDomainCache;
