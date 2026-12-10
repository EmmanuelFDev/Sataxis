import type { QueryClient } from '@tanstack/react-query';
import type { EntityId } from '../entityId';

/**
 * Predicado de coincidencia para identificar elementos en el caché.
 */
export type ItemMatcher<T> = (item: T) => boolean;

/**
 * Función transformadora para aplicar el parche sobre un elemento.
 */
export type ItemUpdater<T> = (item: T) => T;

/**
 * Parchea o actualiza registros específicos dentro de un listado en caché de React Query.
 *
 * @param queryClient Instancia de QueryClient
 * @param queryKey Clave de la consulta (ej: QUERY_KEYS.responsibles.all)
 * @param matcher Función o ID para identificar qué elementos actualizar
 * @param updater Función que recibe el elemento y retorna su versión actualizada
 *
 * @example
 * ```ts
 * patchDomainList<ResponsibleRow>(
 *   queryClient,
 *   QUERY_KEYS.responsibles.all,
 *   (row) => row.personId === updatedPerson.id,
 *   (row) => ({ ...row, personName: updatedPerson.displayName })
 * );
 * ```
 */
export function patchDomainList<T extends Record<string, any>>(
  queryClient: QueryClient,
  queryKey: readonly unknown[],
  matcher: ItemMatcher<T> | EntityId,
  updater: ItemUpdater<T> | Partial<T>
): void {
  const matchFn: ItemMatcher<T> =
    typeof matcher === 'function'
      ? matcher
      : (item: T) => {
        const itemId = item.id;
        return String(itemId) === String(matcher);
      };

  const updateFn: ItemUpdater<T> =
    typeof updater === 'function'
      ? updater
      : (item: T) => ({ ...item, ...updater });

  queryClient.setQueriesData<T[]>({ queryKey, exact: false }, (oldData) => {
    if (!Array.isArray(oldData)) return oldData;
    return oldData.map((item) => (matchFn(item) ? updateFn(item) : item));
  });
}

/**
 * Inserta o actualiza un registro en un listado en caché (Upsert).
 */
export function upsertDomainItem<T extends Record<string, any>>(
  queryClient: QueryClient,
  queryKey: readonly unknown[],
  newItem: T,
  idKey: keyof T = 'id' as keyof T
): void {
  const targetId = newItem[idKey];

  queryClient.setQueriesData<T[]>({ queryKey, exact: false }, (oldData) => {
    if (!Array.isArray(oldData)) return [newItem];
    const exists = oldData.some((item) => String(item[idKey]) === String(targetId));
    if (exists) {
      return oldData.map((item) =>
        String(item[idKey]) === String(targetId) ? { ...item, ...newItem } : item
      );
    }
    return [newItem, ...oldData];
  });
}

/**
 * Elimina un registro de un listado en caché por ID.
 */
export function removeDomainItem<T extends Record<string, any>>(
  queryClient: QueryClient,
  queryKey: readonly unknown[],
  idToRemove: EntityId,
  idKey: keyof T = 'id' as keyof T
): void {
  queryClient.setQueriesData<T[]>({ queryKey, exact: false }, (oldData) => {
    if (!Array.isArray(oldData)) return oldData;
    return oldData.filter((item) => String(item[idKey]) !== String(idToRemove));
  });
}

/**
 * Actualiza directamente la consulta de detalle individual de una entidad en caché (`['entity', id]`).
 */
export function patchDomainDetail<T extends Record<string, any>>(
  queryClient: QueryClient,
  queryKey: readonly unknown[],
  patch: Partial<T> | ItemUpdater<T>
): void {
  const updateFn: ItemUpdater<T> =
    typeof patch === 'function' ? patch : (item: T) => ({ ...item, ...patch });

  queryClient.setQueryData<T>(queryKey, (oldData) => {
    if (!oldData) return oldData;
    return updateFn(oldData);
  });
}