import type { QueryClient, QueryKey } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';

interface IdentifiedRow {
  id: EntityId;
}

interface PagedRows<T extends IdentifiedRow> {
  items: readonly T[];
}

/** Sustituye una entidad conocida en todas las páginas cacheadas del dominio. */
export function replaceRowInPagedQueries<T extends IdentifiedRow>(
  queryClient: QueryClient,
  queryKey: QueryKey,
  replacement: T,
): void {
  queryClient.setQueriesData<PagedRows<T>>(
    { queryKey, exact: false },
    current => {
      if (!current) return current;
      let changed = false;
      const items = current.items.map(item => {
        if (String(item.id) !== String(replacement.id)) return item;
        changed = true;
        return replacement;
      });
      return changed ? { ...current, items } : current;
    },
  );
}
