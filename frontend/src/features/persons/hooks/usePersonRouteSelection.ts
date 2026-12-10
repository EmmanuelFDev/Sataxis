import { useCallback } from 'react';
import type { EntityId } from '@/shared/entityId';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';

export type PersonNavigationMode = 'view' | 'edit';

export function usePersonRouteSelection() {
  const {
    navigation,
    selectEntity,
    replaceSelection,
    clearSelection,
  } = useCatalogEntityNavigation('personId');

  const selectPerson = useCallback((
    id: EntityId,
    mode: PersonNavigationMode = 'view',
    replace = false,
  ) => {
    if (replace) {
      replaceSelection(String(id), mode);
      return;
    }
    selectEntity(String(id), mode);
  }, [replaceSelection, selectEntity]);

  return {
    navigation,
    selectPerson,
    replaceSelection,
    clearSelection,
  };
}
